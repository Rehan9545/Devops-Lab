pipeline {
  // No pipeline-wide agent: each stage asks for what it needs. The approval
  // stage runs with no pod at all, so waiting for a human holds no cluster resources.
  agent none

  triggers {
    // Check GitHub for new commits every ~2 minutes. Commits touching only
    // deploy/ are excluded in the job config (Polling ignores commits in certain
    // paths), otherwise the pipeline's own tag commit would trigger an endless loop.
    pollSCM('H/2 * * * *')
  }

  options {
    // A newer push supersedes an older build, including one waiting for approval.
    disableConcurrentBuilds(abortPrevious: true)
  }

  environment {
    REGISTRY          = 'aksdevopslabcr.azurecr.io'                // ACR login server
    IMAGE             = 'hello-api'
    KUBELET_CLIENT_ID = '60b70687-300a-4834-85c9-284f40ceb233'     // aks-devops-lab-agentpool client ID
    VALUES_FILE       = 'deploy/helm/hello-api/values-dev.yaml'    // dev desired state (Argo CD watches it)
  }

  stages {
    stage('Build') {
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
'''
        }
      }

      stages {
        stage('Version') {
          steps {
            script {
              env.IMAGE_TAG = "${env.BUILD_NUMBER}-${env.GIT_COMMIT.substring(0, 7)}"
              echo "Image tag: ${env.IMAGE_TAG}"
            }
          }
        }

        stage('Test') {
          steps {
            container('dotnet') {
              sh 'dotnet test app/tests/HelloApi.Tests'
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

        stage('Build & Push') {
          steps {
            container('buildkit') {
              sh '''
                export DOCKER_CONFIG=/acr-auth
                buildctl-daemonless.sh build \
                  --frontend dockerfile.v0 \
                  --local context=app \
                  --local dockerfile=app \
                  --output type=image,name=$REGISTRY/$IMAGE:$IMAGE_TAG,push=true
              '''
            }
          }
        }
      }
    }

    stage('Approve deploy to dev') {
      agent none
      steps {
        timeout(time: 30, unit: 'MINUTES') {
          input message: "Deploy hello-api ${env.IMAGE_TAG} to dev?",
                ok: 'Deploy',
                submitter: 'admin'
        }
      }
    }

    stage('Deploy to dev (GitOps)') {
      // Small pod with only the default jnlp container, which already has git.
      agent {
        kubernetes {
          yaml '''
apiVersion: v1
kind: Pod
metadata:
  labels:
    purpose: gitops-deploy
'''
        }
      }
      steps {
        withCredentials([usernamePassword(credentialsId: 'github-creds',
                                          usernameVariable: 'GH_USER',
                                          passwordVariable: 'GH_TOKEN')]) {
          sh '''
            set +x
            AUTH=$(printf '%s:%s' "$GH_USER" "$GH_TOKEN" | base64 -w0)
            gitauth() { git -c "http.extraHeader=Authorization: Basic $AUTH" "$@"; }

            git config user.name  "jenkins-ci"
            git config user.email "jenkins-ci@users.noreply.github.com"

            gitauth fetch -q origin main
            git checkout -q -B main origin/main

            sed -i -E 's|^  tag: .*|  tag: "'"$IMAGE_TAG"'"|' "$VALUES_FILE"

            if git diff --quiet; then
              echo "values-dev.yaml already at $IMAGE_TAG, nothing to commit"
              exit 0
            fi

            git add "$VALUES_FILE"
            git commit -q -m "ci: deploy hello-api $IMAGE_TAG to dev [skip ci]"
            gitauth push -q origin main
            echo "Committed tag $IMAGE_TAG; Argo CD will roll it out"
          '''
        }
      }
    }
  }

  post {
    success { echo "Deployed ${env.REGISTRY}/${env.IMAGE}:${env.IMAGE_TAG} to dev via Git" }
    aborted { echo "Not deployed: approval rejected, timed out, or superseded by a newer push" }
    failure { echo "Pipeline failed" }
  }
}
