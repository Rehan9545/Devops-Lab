// CI pipeline: build once, produce a versioned image. It deploys nothing.
// Deployments happen later, by choice, through pipelines/release.Jenkinsfile.
pipeline {
  agent {
    kubernetes {
      yaml '''
apiVersion: v1
kind: Pod
spec:
  volumes:
    - name: acr-auth
      emptyDir:
        medium: Memory
    - name: buildkit-state
      emptyDir: {}
  containers:
    - name: dotnet
      image: mcr.microsoft.com/dotnet/sdk:10.0
      command: ["sleep"]
      args: ["infinity"]
      env:
        - { name: DOTNET_CLI_HOME, value: /tmp }
        - { name: NUGET_PACKAGES, value: /tmp/nuget }
        - { name: DOTNET_CLI_TELEMETRY_OPTOUT, value: "1" }
        - { name: DOTNET_NOLOGO, value: "1" }
    - name: azcli
      image: mcr.microsoft.com/azure-cli:latest
      command: ["sleep"]
      args: ["infinity"]
      env:
        - { name: AZURE_CONFIG_DIR, value: /tmp/.azure }
      volumeMounts:
        - { name: acr-auth, mountPath: /acr-auth }
    - name: buildkit
      image: moby/buildkit:rootless
      command: ["sleep"]
      args: ["infinity"]
      env:
        - { name: BUILDKITD_FLAGS, value: --oci-worker-no-process-sandbox }
      securityContext:
        runAsUser: 1000
        runAsGroup: 1000
        seccompProfile: { type: Unconfined }
        appArmorProfile: { type: Unconfined }
      volumeMounts:
        - { name: acr-auth, mountPath: /acr-auth, readOnly: true }
        - { name: buildkit-state, mountPath: /home/user/.local/share/buildkit }
    - name: trivy
      # Pinned exact version, never "latest": Trivy's own releases were
      # compromised in March 2026 (CVE-2026-33634, v0.69.4-0.69.6).
      # Next hardening step: pin by digest.
      image: aquasec/trivy:0.77.0
      command: ["sleep"]
      args: ["infinity"]
      env:
        - { name: TRIVY_CACHE_DIR, value: /tmp/trivy-cache }
'''
    }
  }

  triggers {
    // Check GitHub for new commits every ~2 minutes. The job config excludes
    // deploy/.* from polling: release commits only change deploy/ and must not
    // trigger a rebuild.
    pollSCM('H/2 * * * *')
  }

  options {
    // A newer push supersedes an older, still-running build.
    disableConcurrentBuilds(abortPrevious: true)
  }

  environment {
    REGISTRY          = 'aksdevopslabcr.azurecr.io'                // ACR login server
    IMAGE             = 'hello-api'
    KUBELET_CLIENT_ID = '60b70687-300a-4834-85c9-284f40ceb233'     // aks-devops-lab-agentpool client ID
    SONAR_URL         = 'http://sonarqube.sonarqube.svc.cluster.local:9000'  // in-cluster, not via Traefik
    SONAR_PROJECT     = 'hello-api'
  }

  stages {
    stage('Version') {
      steps {
        script {
          env.IMAGE_TAG = "${env.BUILD_NUMBER}-${env.GIT_COMMIT.substring(0, 7)}"
          // Commit time as the image timestamp: rebuilding the same commit gives the same image
          env.SOURCE_DATE_EPOCH = sh(returnStdout: true, script: 'git log -1 --format=%ct').trim()
          currentBuild.displayName = "#${env.BUILD_NUMBER} ${env.IMAGE_TAG}"
          echo "Image tag: ${env.IMAGE_TAG}"
        }
      }
    }

    stage('Test + SonarQube analysis') {
      // The scanner wraps the build: "begin" hooks into MSBuild, the build and
      // tests run (with coverage), "end" uploads everything and, with
      // sonar.qualitygate.wait, waits for the Quality Gate and fails the build
      // if the gate fails.
      steps {
        container('dotnet') {
          withCredentials([string(credentialsId: 'sonar-token', variable: 'SONAR_TOKEN')]) {
            sh '''
              set +x
              export PATH="$PATH:/tmp/tools"
              dotnet tool install --tool-path /tmp/tools dotnet-sonarscanner > /dev/null

              dotnet sonarscanner begin \
                /k:"$SONAR_PROJECT" \
                /d:sonar.host.url="$SONAR_URL" \
                /d:sonar.token="$SONAR_TOKEN" \
                /d:sonar.cs.opencover.reportsPaths="**/coverage.opencover.xml" \
                /d:sonar.qualitygate.wait=true

              dotnet build app/tests/HelloApi.Tests
              dotnet test app/tests/HelloApi.Tests --no-build \
                --collect:"XPlat Code Coverage" \
                --results-directory "$WORKSPACE/TestResults" \
                -- DataCollectionRunSettings.DataCollectors.DataCollector.Configuration.Format=opencover

              dotnet sonarscanner end /d:sonar.token="$SONAR_TOKEN"
            '''
          }
        }
      }
    }

    stage('ACR login (kubelet managed identity)') {
      steps {
        container('azcli') {
          sh '''
            set +x
            az login --identity --client-id "$KUBELET_CLIENT_ID" \
              --allow-no-subscriptions --output none

            TOKEN=$(az acr login --name "$REGISTRY" --expose-token --query accessToken -o tsv)
            AUTH=$(printf '00000000-0000-0000-0000-000000000000:%s' "$TOKEN" | base64 -w0)
            printf '{"auths":{"%s":{"auth":"%s"}}}' "$REGISTRY" "$AUTH" > /acr-auth/config.json
            chmod 644 /acr-auth/config.json
            echo "ACR token obtained via managed identity (no stored secret)"
          '''
        }
      }
    }

    stage('Build image (local)') {
      // Build to a tar file in the workspace, NOT to the registry yet.
      steps {
        container('buildkit') {
          sh '''
            buildctl-daemonless.sh build \
              --frontend dockerfile.v0 \
              --local context=app \
              --local dockerfile=app \
              --opt build-arg:SOURCE_DATE_EPOCH=$SOURCE_DATE_EPOCH \
              --output type=docker,name=$REGISTRY/$IMAGE:$IMAGE_TAG,dest=image.tar
          '''
        }
      }
    }

    stage('Scan image (Trivy)') {
      // Gate: fail on HIGH/CRITICAL vulnerabilities that have a fix available.
      // Reports are written first, so they exist even when the gate fails.
      steps {
        container('trivy') {
          sh '''
            trivy image --input image.tar --scanners vuln --format json      --output trivy-report.json
            trivy image --input image.tar --scanners vuln --format cyclonedx --output sbom.cdx.json
            trivy image --input image.tar --scanners vuln --format table \
              --severity HIGH,CRITICAL --ignore-unfixed --exit-code 1
          '''
        }
      }
    }

    stage('Push image') {
      // Only reached if the scan passed. Same Dockerfile, same commit timestamp,
      // layers from the cache of the build above: the image that was scanned.
      steps {
        container('buildkit') {
          sh '''
            export DOCKER_CONFIG=/acr-auth
            buildctl-daemonless.sh build \
              --frontend dockerfile.v0 \
              --local context=app \
              --local dockerfile=app \
              --opt build-arg:SOURCE_DATE_EPOCH=$SOURCE_DATE_EPOCH \
              --output type=image,name=$REGISTRY/$IMAGE:$IMAGE_TAG,push=true
          '''
        }
      }
    }
  }

  post {
    always {
      // Keep the scan report and the SBOM (list of everything inside the image) with the build
      archiveArtifacts artifacts: 'trivy-report.json, sbom.cdx.json', allowEmptyArchive: true
    }
    success { echo "Image ready: ${env.REGISTRY}/${env.IMAGE}:${env.IMAGE_TAG}. Deploy it with the hello-api-release job." }
    failure { echo "Build failed: no image produced" }
  }
}
