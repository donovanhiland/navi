#!/usr/bin/env bash
# The "Check" status: passes only when every CI job passed, or when a Mac job was skipped because
# the "changes" job said this pull request does not need a Mac.
#
#   MAC=true|false scripts/ci-check-results.sh <job>=<result>...
set -euo pipefail

(( $# > 0 )) || { echo "No job results given."; exit 1; }
status=0
for entry in "$@"; do
  job=${entry%%=*}
  result=${entry#*=}
  echo "$job: $result"
  [[ $result == success ]] && continue
  if [[ $result == skipped && ${MAC:-} == false ]]; then
    case $job in
      test | build | release-dry-run) continue ;;
    esac
  fi
  echo "$job did not pass."
  status=1
done
exit $status
