#!/usr/bin/env bash
# Tests the review-dictations digest on the shared trace fixtures. Runs on Linux and macOS.
set -euo pipefail
# shellcheck source=lib.sh
source "$(dirname "$0")/lib.sh"

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
script=$root/.claude/skills/review-dictations/scripts/digest.py
for name in quiet-reuse fresh-tail; do
  mkdir -p "$work/traces/$name"
  cp "$root/shared-fixtures/dictation/traces/$name.json" "$work/traces/$name/trace.json"
done

digest() { python3 "$script" --traces-dir "$work/traces" --eval-dir "$work/eval" "$@"; }
has() { if grep -qF -- "$2" <<<"$1"; then echo yes; else echo no; fi; }

test_prints_each_stage_and_no_private_context() {
  local out
  out=$(digest)
  assert_eq yes "$(has "$out" "heard (pass 0, timer): Cedar kit is ready. Open the trunk.")" "heard"
  assert_eq yes "$(has "$out" "vocabulary: CedarKit is ready. Open the trunk.")" "vocabulary"
  assert_eq yes "$(has "$out" "final: CedarKit is ready. Open the trail map.")" "final"
  assert_eq yes "$(has "$out" "wait: 300 ms after release (210 for quiet, 90 for text)")" "wait"
  assert_eq no "$(has "$out" "Example Editor")" "no app name"
}

test_reports_sound_that_gave_no_words() {
  assert_eq yes "$(has "$(digest)" "last word ends at 1.2 s, later sound near 3.8 s")" "silent sound"
}

test_marked_dictations_are_not_read_again() {
  digest --mark 2026-12-20T23:00:00.000Z >/dev/null
  local out
  out=$(digest)
  assert_eq yes "$(has "$out" "1 to review, 2 saved.")" "only the newer one"
  assert_eq yes "$(has "$out" "--mark 2026-12-20T23:00:01.000Z")" "next mark"
  digest --mark 2026-12-20T23:00:01.000Z >/dev/null
  assert_eq "Too few: 0 to review, 2 saved." "$(digest)" "nothing left"
  assert_eq yes "$(has "$(digest --last 2)" "2 to review, 2 saved.")" "last ignores the mark"
  rm -r "$work/eval"
}

test_below_the_minimum_prints_no_text() {
  assert_eq "Too few: 2 to review, 2 saved." "$(digest --min 20)" "minimum"
}

test_bad_input() {
  assert_fails "mark that is not a time" digest --mark yesterday
  mkdir -p "$work/traces/broken" && echo '{' > "$work/traces/broken/trace.json"
  assert_eq yes "$(has "$(digest)" "Skipped 1 unreadable bundles.")" "broken bundle"
  rm -r "$work/traces/broken"
  assert_eq yes "$(has "$(python3 "$script" --traces-dir "$work/none")" "No saved dictations.")" "no folder"
}

run_tests
