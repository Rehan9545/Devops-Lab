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
'''
    }
  }

  environment {
    REGISTRY          = 'aksdevopslabcr.azurecr.io'          // your ACR login server
    IMAGE             = 'hello-api'
    KUBELET_CLIENT_ID = '60b70687-300a-4834-85c9-284f40ceb233'     // aks-devops-lab-agentpool client ID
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

  post {
    success { echo "Pushed ${env.REGISTRY}/${env.IMAGE}:${env.IMAGE_TAG}" }
    failure { echo "Pipeline failed" }
  }
}
