#!/usr/bin/env bash
# Tests scripts/ci-needs-mac.sh and scripts/ci-check-results.sh. Runs on Linux and macOS.
set -euo pipefail
# shellcheck source=lib.sh
source "$(dirname "$0")/lib.sh"

needs() { printf '%s\n' "$@" | GITHUB_OUTPUT='' "$root/scripts/ci-needs-mac.sh" 2>/dev/null; }
check() { MAC=$1 "$root/scripts/ci-check-results.sh" "${@:2}"; }

test_paths_that_skip_the_mac() {
  assert_eq "mac=false" "$(needs windows/App/NaviApp.cs)" "Windows app"
  assert_eq "mac=false" "$(needs telemetry/src/index.js docs/telemetry.md AGENTS.md)" "server and docs"
  assert_eq "mac=false" "$(needs .github/workflows/windows.yml)" "Windows workflow"
}

test_paths_that_need_the_mac() {
  local path
  for path in App/Sources/NaviApp.swift Packages/NaviCore/Package.swift Packages/NaviCore/README.md \
    iOS/project.yml project.yml shared-fixtures/history/history.json scripts/ci-release.sh \
    scripts/ci-needs-mac.sh .github/workflows/ci.yml .github/workflows/release.yml brand-new/file \
    '"docs/caf\303\251.md"'; do
    assert_eq "mac=true" "$(needs "$path")" "$path"
  done
}

test_one_mac_path_is_enough() {
  assert_eq "mac=true" "$(needs windows/App/NaviApp.cs App/Sources/NaviApp.swift docs/privacy.md)" "mixed"
}

test_no_paths_needs_the_mac() {
  assert_eq "mac=true" "$(GITHUB_OUTPUT='' "$root/scripts/ci-needs-mac.sh" </dev/null)" "empty list"
}

test_writes_github_output() {
  local output_file
  output_file=$(mktemp)
  echo docs/privacy.md | GITHUB_OUTPUT=$output_file "$root/scripts/ci-needs-mac.sh" >/dev/null
  assert_eq "mac=false" "$(cat "$output_file")" "GITHUB_OUTPUT"
}

test_check_passes() {
  assert_eq 0 "$(check true changes=success test=success build=success >/dev/null; echo $?)" "all passed"
  assert_eq 0 "$(check false changes=success test=skipped build=skipped release-dry-run=skipped telemetry=success >/dev/null; echo $?)" "Mac skipped on purpose"
}

test_check_fails() {
  assert_fails "skipped, but a Mac was needed" check true changes=success test=skipped
  assert_fails "changes job gave no answer" check "" changes=failure test=skipped
  assert_fails "changes job failed" check false changes=failure test=skipped
  assert_fails "Mac job failed" check false changes=success test=failure
  assert_fails "Mac job never got a machine" check true changes=success build=cancelled
  assert_fails "a Linux job was skipped" check false changes=success telemetry=skipped
  assert_fails "no results" check true
}

run_tests
