#!/bin/bash
# Records lossless clips through Navi's real encoder and scores the files against them.
#
#   quality.sh [clip ...]    code-scroll dark-text cursor web window-drag code-5k (default: all)
#
# OUT=<folder>      where clips and files go (default: a temporary folder, about 3 GB)
# STEP=10           score every 10th frame, for a quick look. Saved results use every frame
# VIDEO=<file.mkv>  a lossless RGB clip of your own to add as "video", with VIDEO_FPS (default 30)
#
# Needs ffmpeg with libvmaf, and uv.
set -euo pipefail
cd "$(dirname "$0")/.."
out=${OUT:-$(mktemp -d)}
mkdir -p "$out"
clips=("$@")
[ $# -gt 0 ] || clips=(code-scroll dark-text cursor web window-drag code-5k)
flags=(-c release -Xswiftc -enable-testing)
swift build --build-tests "${flags[@]}"
export NAVI_QUALITY_OUT=$out

run() {
  NAVI_QUALITY_STEP=$1 NAVI_QUALITY_CLIPS=$2 swift test --skip-build "${flags[@]}" --filter QualityBench 2>&1 |
    grep -E '^(REFERENCE|ENCODED)|error:|✘' || true
}

for clip in "${clips[@]}"; do
  [ -f "$out/$clip.json" ] || run reference "$clip"
done
if [ -n "${VIDEO:-}" ]; then
  ln -sf "$(realpath "$VIDEO")" "$out/video.mkv"
  echo "{\"crop\":[1000,700,1000,600],\"fps\":[${VIDEO_FPS:-30}]}" >"$out/video.json"
  clips+=(video)
fi
for clip in "${clips[@]}"; do run encode "$clip"; done
files=()
for clip in "${clips[@]}"; do files+=("$out/$clip.navi.mp4"); done
JSONL=$out/results.jsonl Bench/quality-score.py "$out" "${files[@]}"
echo "Files and results.jsonl are in $out"
