// Release pipeline: deploy the output of one CI build to an environment and,
// for client environments, to the clients you choose.
//
// How it is linked to the CI job (hello-api):
//   1. CI_BUILD parameter (Run Parameter): a dropdown of hello-api's SUCCESSFUL
//      builds. Only builds that passed tests, the Sonar gate and Trivy appear.
//   2. copyArtifacts: copies release.json, the "receipt" that build archived
//      (tag, digest, commit). The CI job allows this with copyArtifactPermission.
//   3. The tag AND digest from that receipt are written into the values files,
//      so Kubernetes pulls exactly the image that was scanned.
//
// Clients are discovered from the folders under deploy/envs/<env>/, so a new
// client folder shows up here with no pipeline change.

def CLIENTS = []
def RELEASE = [:]

pipeline {
  agent none

  parameters {
    choice(name: 'ENVIRONMENT', choices: ['dev', 'uat', 'prod'], description: 'Where to release')
    run(name: 'CI_BUILD', projectName: 'hello-api', filter: 'SUCCESSFUL',
        description: 'Which CI build to release (only successful builds are listed)')
  }

  options {
    disableConcurrentBuilds()   // one release at a time, so commits never race
  }

  stages {
    stage('Read CI build manifest') {
      agent {
        kubernetes {
          yaml '''
apiVersion: v1
kind: Pod
metadata:
  labels:
    purpose: release-read
'''
        }
      }
      steps {
        script {
          if (!env.CI_BUILD_NUMBER) {
            error 'No CI build selected. If this is the first run after a pipeline change, ' +
                  'run again with "Build with Parameters".'
          }
          try {
            copyArtifacts(projectName: 'hello-api',
                          selector: specific(env.CI_BUILD_NUMBER),
                          filter: 'release.json',
                          fingerprintArtifacts: true)
          } catch (e) {
            error "hello-api #${env.CI_BUILD_NUMBER} has no release.json. It was built before " +
                  "release manifests existed, or was skipped. Pick a newer CI build."
          }

          def m = readJSON file: 'release.json'
          RELEASE = [build: m.ciBuild, tag: m.tag, digest: m.digest, commit: m.commit, url: m.buildUrl]
          echo "Releasing hello-api #${RELEASE.build}: ${RELEASE.tag} (${RELEASE.digest})"

          CLIENTS = sh(returnStdout: true,
                       script: "find deploy/envs/${params.ENVIRONMENT} -mindepth 1 -maxdepth 1 -type d -printf '%f\\n' | sort")
                    .trim().tokenize('\n')
          echo "Clients in ${params.ENVIRONMENT}: ${CLIENTS ?: 'none (shared environment)'}"
        }
      }
    }

    stage('Choose and approve') {
      agent none   // waiting for a human holds no pod
      steps {
        script {
          def questions = []
          CLIENTS.each { c ->
            questions << booleanParam(name: c, defaultValue: false, description: "Release to ${c}")
          }
          questions << string(name: 'REASON', defaultValue: '',
                              description: 'Why: change ticket, release note or reason')

          def answer
          timeout(time: 30, unit: 'MINUTES') {
            answer = input(message: "Release hello-api ${RELEASE.tag} (CI build #${RELEASE.build}) " +
                                    "to ${params.ENVIRONMENT.toUpperCase()}?",
                           ok: 'Release',
                           submitter: 'admin',
                           submitterParameter: 'APPROVER',
                           parameters: questions)
          }

          def chosen = CLIENTS.findAll { answer[it] }
          if (CLIENTS && !chosen) { error 'No client selected: nothing to release' }

          def files = CLIENTS ? chosen.collect { "deploy/envs/${params.ENVIRONMENT}/${it}/values.yaml" }
                              : ["deploy/envs/${params.ENVIRONMENT}/values.yaml"]

          env.RELEASE_TAG     = RELEASE.tag
          env.RELEASE_DIGEST  = RELEASE.digest
          env.RELEASE_CIBUILD = RELEASE.build
          env.RELEASE_TARGETS = CLIENTS ? chosen.join(', ') : params.ENVIRONMENT
          env.RELEASE_FILES   = files.join(' ')
          env.RELEASE_BY      = answer.APPROVER
          env.RELEASE_REASON  = answer.REASON ?: 'no reason given'
          currentBuild.displayName = "#${env.BUILD_NUMBER} ${env.RELEASE_TAG} → ${params.ENVIRONMENT}"
          currentBuild.description = "CI #${env.RELEASE_CIBUILD} to ${env.RELEASE_TARGETS} (by ${env.RELEASE_BY})"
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
              grep -q '^  tag: '    "$f" || { echo "No image.tag line in $f";    exit 1; }
              grep -q '^  digest: ' "$f" || { echo "No image.digest line in $f"; exit 1; }
              sed -i -E 's|^  tag: .*|  tag: "'"$RELEASE_TAG"'"|' "$f"
              sed -i -E 's|^  digest: "[^"]*"|  digest: "'"$RELEASE_DIGEST"'"|' "$f"
              echo "  $f -> $RELEASE_TAG ($RELEASE_DIGEST)"
            done

            if git diff --quiet; then
              echo "Already at $RELEASE_TAG, nothing to commit"
              exit 0
            fi

            git add $RELEASE_FILES
            git commit -q -m "release: hello-api $RELEASE_TAG to $ENVIRONMENT ($RELEASE_TARGETS)" \
                          -m "CI build: hello-api #$RELEASE_CIBUILD" \
                          -m "Image digest: $RELEASE_DIGEST" \
                          -m "Approved by: $RELEASE_BY" \
                          -m "Reason: $RELEASE_REASON"
            gitauth push -q origin main
            echo "Released $RELEASE_TAG to $ENVIRONMENT: $RELEASE_TARGETS"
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
