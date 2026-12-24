pipeline {
  agent {
    kubernetes {
      yaml '''
        apiVersion: v1
        kind: Pod
        spec:
          containers:
          - name: dotnet
            image: mcr.microsoft.com/dotnet/sdk:10.0
            command: ["cat"]
            tty: true
            env:
            - name: DOTNET_CLI_HOME
              value: /tmp
            - name: NUGET_PACKAGES
              value: /tmp/nuget
            - name: DOTNET_CLI_TELEMETRY_OPTOUT
              value: "1"
            - name: DOTNET_NOLOGO
              value: "1"
          - name: buildkit
            image: moby/buildkit:rootless
            command: ["cat"]
            tty: true
            env:
            - name: BUILDKITD_FLAGS
              value: --oci-worker-no-process-sandbox
            securityContext:
              runAsUser: 1000
              runAsGroup: 1000
              seccompProfile:
                type: Unconfined
              appArmorProfile:
                type: Unconfined
            volumeMounts:
            - name: buildkitd
              mountPath: /home/user/.local/share/buildkit
          volumes:
          - name: buildkitd
            emptyDir: {}
      '''
    }
  }

  environment {
    REGISTRY = 'devopslabcr.azurecr.io'
    IMAGE    = 'hello-api'
  }

  stages {
    stage('Version') {
      steps {
        script {
          env.IMAGE_TAG = "${env.BUILD_NUMBER}-${env.GIT_COMMIT.substring(0, 7)}"
        }
        echo "Building ${REGISTRY}/${IMAGE}:${IMAGE_TAG}"
      }
    }

    stage('Test') {
      steps {
        container('dotnet') {
          sh 'dotnet test app/tests/HelloApi.Tests'
        }
      }
    }

    stage('Build & Push') {
      steps {
        container('buildkit') {
          withCredentials([usernamePassword(credentialsId: 'acr-creds',
                                            usernameVariable: 'ACR_USER',
                                            passwordVariable: 'ACR_PASS')]) {
            sh '''
              export DOCKER_CONFIG=$(mktemp -d)
              AUTH=$(printf '%s:%s' "$ACR_USER" "$ACR_PASS" | base64 | tr -d '\\n')
              printf '{"auths":{"%s":{"auth":"%s"}}}' "$REGISTRY" "$AUTH" > "$DOCKER_CONFIG/config.json"

              buildctl-daemonless.sh build \
                --frontend dockerfile.v0 \
                --local context=app \
                --local dockerfile=app \
                --output type=image,name=$REGISTRY/$IMAGE:$IMAGE_TAG,push=true

              rm -rf "$DOCKER_CONFIG"
            '''
          }
        }
      }
    }
  }

  post {
    success { echo "Pushed ${REGISTRY}/${IMAGE}:${IMAGE_TAG}" }
    failure { echo "Pipeline failed. Check the stage that went red." }
  }
}
