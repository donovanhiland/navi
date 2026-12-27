#!/usr/bin/env bash
# Decides if a pull request needs the Mac jobs in ci.yml. Reads changed paths on stdin, one per
# line, and prints mac=true or mac=false (and adds it to $GITHUB_OUTPUT on GitHub).
#
#   git diff --name-only --no-renames HEAD^1 HEAD | scripts/ci-needs-mac.sh
#
# Only paths listed here skip the Mac. Anything else, and an empty list, needs it, so a new
# folder is tested until someone adds it.
set -euo pipefail

mac=false
count=0
while IFS= read -r path || [[ -n $path ]]; do
  count=$((count + 1))
  case $path in
    windows/* | telemetry/* | docs/*) ;;
    AGENTS.md | CONTRIBUTING.md | README.md) ;;
    .github/CODEOWNERS | .github/pull_request_template.md) ;;
    .github/workflows/windows.yml | .github/workflows/windows-media.yml) ;;
    *)
      echo "Needs a Mac: $path" >&2
      mac=true
      ;;
  esac
done
if (( count == 0 )); then mac=true; fi

echo "mac=$mac"
if [[ -n ${GITHUB_OUTPUT:-} ]]; then echo "mac=$mac" >> "$GITHUB_OUTPUT"; fi
