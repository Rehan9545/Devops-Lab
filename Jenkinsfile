// CI pipeline: build once, produce a versioned image. It deploys nothing.
// Deployments happen later, by choice, through pipelines/release.Jenkinsfile,
// which picks one of THIS job's successful builds and reads its release.json.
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
    // Check GitHub for new commits every ~2 minutes. Commits that only touch
    // deploy/ (release commits) are skipped by the "Version" stage below, NOT by
    // the job's "Excluded Regions" setting: that setting makes polling need a
    // workspace, which ephemeral agent pods never leave behind.
    pollSCM('H/2 * * * *')
  }

  options {
    // A newer push supersedes an older, still-running build.
    disableConcurrentBuilds(abortPrevious: true)
    // Only the release job may copy this job's artifacts (release.json).
    copyArtifactPermission('hello-api-release')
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
          // Skip CI when everything changed since the last successful build is
          // under deploy/: that is a release (desired-state) change, not code.
          withEnv(["BASE_COMMIT=${env.GIT_PREVIOUS_SUCCESSFUL_COMMIT ?: ''}"]) {
            def onlyDeploy = sh(returnStatus: true, script: '''
              [ -n "$BASE_COMMIT" ] || exit 1
              files=$(git diff --name-only "$BASE_COMMIT" HEAD) || exit 1
              [ -n "$files" ] && ! printf '%s\\n' "$files" | grep -qv '^deploy/'
            ''') == 0
            if (onlyDeploy) {
              env.SKIP_CI = 'true'
              currentBuild.result = 'NOT_BUILT'
              currentBuild.description = 'Only deploy/ changed: nothing to build'
              echo 'Only deploy/ changed since the last successful build. Skipping CI.'
            }
          }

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
      when { expression { env.SKIP_CI != 'true' } }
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
      when { expression { env.SKIP_CI != 'true' } }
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
      when { expression { env.SKIP_CI != 'true' } }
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
      when { expression { env.SKIP_CI != 'true' } }
      steps {
        container('trivy') {
          sh '''
            trivy image --input image.tar --scanners vuln --no-progress --format json      --output trivy-report.json
            trivy image --input image.tar --scanners vuln --no-progress --format cyclonedx --output sbom.cdx.json
            trivy image --input image.tar --scanners vuln --no-progress --format table \
              --severity HIGH,CRITICAL --ignore-unfixed --exit-code 1
          '''
        }
      }
    }

    stage('Push image') {
      // Only reached if the scan passed. Same Dockerfile, same commit timestamp,
      // layers from the cache of the build above: the image that was scanned.
      // --metadata-file records the pushed image's digest for the release manifest.
      when { expression { env.SKIP_CI != 'true' } }
      steps {
        container('buildkit') {
          sh '''
            export DOCKER_CONFIG=/acr-auth
            buildctl-daemonless.sh build \
              --frontend dockerfile.v0 \
              --local context=app \
              --local dockerfile=app \
              --opt build-arg:SOURCE_DATE_EPOCH=$SOURCE_DATE_EPOCH \
              --output type=image,name=$REGISTRY/$IMAGE:$IMAGE_TAG,push=true \
              --metadata-file push-metadata.json
          '''
        }
      }
    }

    stage('Release manifest') {
      // The "receipt" the release job copies (copyArtifacts): what this build
      // produced, identified by digest, and the gates it passed.
      when { expression { env.SKIP_CI != 'true' } }
      steps {
        sh '''
          DIGEST=$(grep -o '"containerimage.digest": *"sha256:[0-9a-f]*"' push-metadata.json | grep -o 'sha256:[0-9a-f]*')
          [ -n "$DIGEST" ] || { echo "No image digest found in push-metadata.json"; exit 1; }

          printf '{\\n'                                         >  release.json
          printf '  "ciJob": "%s",\\n'       "$JOB_NAME"        >> release.json
          printf '  "ciBuild": "%s",\\n'     "$BUILD_NUMBER"    >> release.json
          printf '  "commit": "%s",\\n'      "$GIT_COMMIT"      >> release.json
          printf '  "image": "%s",\\n'       "$REGISTRY/$IMAGE" >> release.json
          printf '  "tag": "%s",\\n'         "$IMAGE_TAG"       >> release.json
          printf '  "digest": "%s",\\n'      "$DIGEST"          >> release.json
          printf '  "qualityGate": "PASSED",\\n'                >> release.json
          printf '  "trivy": "no fixable HIGH/CRITICAL",\\n'    >> release.json
          printf '  "buildUrl": "%s"\\n'     "$BUILD_URL"       >> release.json
          printf '}\\n'                                         >> release.json
          cat release.json
        '''
      }
    }
  }

  post {
    always {
      // Release manifest, scan report and SBOM (everything inside the image) stay with the build
      archiveArtifacts artifacts: 'release.json, trivy-report.json, sbom.cdx.json',
                       allowEmptyArchive: true, fingerprint: true
    }
    success  { echo "Image ready: ${env.REGISTRY}/${env.IMAGE}:${env.IMAGE_TAG}. Release it with hello-api-release, choosing build #${env.BUILD_NUMBER}." }
    notBuilt { echo 'Skipped: only deploy/ changed.' }
    failure  { echo 'Build failed: no image produced' }
  }
}
