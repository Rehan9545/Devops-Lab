// Release pipeline: deploy an already-built version to an environment and,
// for client environments, to the clients you choose.
//
//   1. Build with Parameters: pick ENVIRONMENT
//   2. Jenkins lists recent image tags from ACR and that environment's clients
//   3. You pick the version, tick clients, give a reason, and approve
//   4. Jenkins sets image.tag in each selected values file: ONE commit per release
//   5. Argo CD deploys whatever Git now says (only environments that have an
//      Argo CD Application; today that is dev)
//
// Clients are discovered from the folders under deploy/envs/<env>/, so a new
// client folder shows up here with no pipeline change.

def TAGS    = []
def CLIENTS = []

pipeline {
  agent none

  parameters {
    choice(name: 'ENVIRONMENT', choices: ['dev', 'uat', 'prod'], description: 'Where to release')
  }

  options {
    disableConcurrentBuilds()   // one release at a time, so commits never race
  }

  environment {
    REGISTRY          = 'aksdevopslabcr.azurecr.io'
    IMAGE             = 'hello-api'
    KUBELET_CLIENT_ID = '60b70687-300a-4834-85c9-284f40ceb233'     // aks-devops-lab-agentpool client ID
  }

  stages {
    stage('Gather versions and clients') {
      agent {
        kubernetes {
          yaml '''
apiVersion: v1
kind: Pod
spec:
  containers:
    - name: azcli
      image: mcr.microsoft.com/azure-cli:latest
      command: ["sleep"]
      args: ["infinity"]
      env:
        - { name: AZURE_CONFIG_DIR, value: /tmp/.azure }
'''
        }
      }
      steps {
        container('azcli') {
          script {
            TAGS = sh(returnStdout: true, script: '''
              set +x
              az login --identity --client-id "$KUBELET_CLIENT_ID" \
                --allow-no-subscriptions --output none
              az acr repository show-tags --name "$REGISTRY" --repository "$IMAGE" \
                --orderby time_desc --top 20 -o tsv
            ''').trim().tokenize('\n')
          }
        }
        script {
          CLIENTS = sh(returnStdout: true,
                       script: "find deploy/envs/${params.ENVIRONMENT} -mindepth 1 -maxdepth 1 -type d -printf '%f\\n' | sort")
                    .trim().tokenize('\n')
          if (!TAGS) { error "No images found for ${env.IMAGE} in ${env.REGISTRY}" }
          echo "Versions available (newest first): ${TAGS}"
          echo "Clients in ${params.ENVIRONMENT}: ${CLIENTS ?: 'none (shared environment)'}"
        }
      }
    }

    stage('Choose and approve') {
      agent none   // waiting for a human holds no pod
      steps {
        script {
          def questions = [ choice(name: 'VERSION', choices: TAGS.join('\n'),
                                   description: 'Image tag to release (newest first)') ]
          CLIENTS.each { c ->
            questions << booleanParam(name: c, defaultValue: false, description: "Release to ${c}")
          }
          questions << string(name: 'REASON', defaultValue: '',
                              description: 'Why: change ticket, release note or reason')

          def answer
          timeout(time: 30, unit: 'MINUTES') {
            answer = input(message: "Release hello-api to ${params.ENVIRONMENT.toUpperCase()}",
                           ok: 'Release',
                           submitter: 'admin',
                           submitterParameter: 'APPROVER',
                           parameters: questions)
          }

          def chosen = CLIENTS.findAll { answer[it] }
          if (CLIENTS && !chosen) { error 'No client selected: nothing to release' }

          def files = CLIENTS ? chosen.collect { "deploy/envs/${params.ENVIRONMENT}/${it}/values.yaml" }
                              : ["deploy/envs/${params.ENVIRONMENT}/values.yaml"]

          env.RELEASE_VERSION = answer.VERSION
          env.RELEASE_TARGETS = CLIENTS ? chosen.join(', ') : params.ENVIRONMENT
          env.RELEASE_FILES   = files.join(' ')
          env.RELEASE_BY      = answer.APPROVER
          env.RELEASE_REASON  = answer.REASON ?: 'no reason given'
          currentBuild.displayName = "#${env.BUILD_NUMBER} ${env.RELEASE_VERSION} → ${params.ENVIRONMENT}"
          currentBuild.description = "${env.RELEASE_TARGETS} (by ${env.RELEASE_BY})"
        }
      }
    }

    stage('Commit release to Git') {
      agent {
        kubernetes {
          yaml '''
apiVersion: v1
kind: Pod
metadata:
  labels:
    purpose: gitops-release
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

            git config user.name  "jenkins-release"
            git config user.email "jenkins-release@users.noreply.github.com"

            gitauth fetch -q origin main
            git checkout -q -B main origin/main

            for f in $RELEASE_FILES; do
              grep -q '^  tag: ' "$f" || { echo "No image.tag line in $f"; exit 1; }
              sed -i -E 's|^  tag: .*|  tag: "'"$RELEASE_VERSION"'"|' "$f"
              echo "  $f -> $RELEASE_VERSION"
            done

            if git diff --quiet; then
              echo "Already at $RELEASE_VERSION, nothing to commit"
              exit 0
            fi

            git add $RELEASE_FILES
            git commit -q -m "release: hello-api $RELEASE_VERSION to $ENVIRONMENT ($RELEASE_TARGETS)" \
                          -m "Approved by: $RELEASE_BY" \
                          -m "Reason: $RELEASE_REASON"
            gitauth push -q origin main
            echo "Released $RELEASE_VERSION to $ENVIRONMENT: $RELEASE_TARGETS"
          '''
        }
      }
    }
  }

  post {
    success { echo "Release committed. Argo CD will sync environments it manages (currently dev)." }
    aborted { echo "Release not made: rejected, timed out, or cancelled" }
    failure { echo "Release failed: nothing was committed" }
  }
}
