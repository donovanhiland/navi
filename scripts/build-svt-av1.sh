#!/bin/bash
# Builds Packages/NaviRecording/Vendor/SvtAv1Enc.xcframework, the AV1 encoder behind "Small file".
#
#   scripts/build-svt-av1.sh
#
# Needs Xcode, git, and uv (it fetches cmake and ninja for this run only). The source is a pinned
# commit plus scripts/svt-av1/screen-recording.patch, which says what it changes and why. Only the
# Apple silicon half holds the encoder. Navi hides the button on Intel, so that half is a stub.
set -euo pipefail
version=v4.3.0
commit=e3d63405f9ba8219913a7276c2c47d10e5d022fe
scripts=$(cd "$(dirname "$0")" && pwd)
vendor=$(dirname "$scripts")/Packages/NaviRecording/Vendor
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

git -c advice.detachedHead=false clone -q --depth 1 -b "$version" https://gitlab.com/AOMediaCodec/SVT-AV1.git "$work/src"
[ "$(git -C "$work/src" rev-parse HEAD)" = "$commit" ] || { echo "$version is not $commit" >&2; exit 1; }

git -C "$work/src" apply "$scripts/svt-av1/screen-recording.patch"

mkdir -p "$work/x86_64"
xcrun clang -arch x86_64 -mmacosx-version-min=15.0 -O2 -Wall -Werror -I "$work/src/Source/API" \
  -c "$scripts/svt-av1/intel-stub.c" -o "$work/x86_64/intel-stub.o"
xcrun libtool -static -o "$work/x86_64/libSvtAv1Enc.a" "$work/x86_64/intel-stub.o"

# The mobile build leaves out code for 10-bit video and presets below 9. Screen recordings need
# palette and intra block copy, so those two stay in. No Mac runs the SVE code. large-blocks.h makes
# the encoder give its memory back when it is done.
ninja=$(uv tool run --from ninja python -c 'import ninja, os; print(os.path.join(ninja.BIN_DIR, "ninja"))')
CFLAGS="-DCONFIG_ENABLE_PALETTE=1 -DCONFIG_ENABLE_INTRA_BC=1 -include $scripts/svt-av1/large-blocks.h" \
  uv tool run --from cmake cmake -S "$work/src" -B "$work/arm64" -G Ninja -DCMAKE_MAKE_PROGRAM="$ninja" \
  -DCMAKE_SYSTEM_NAME=Darwin -DCMAKE_SYSTEM_PROCESSOR=arm64 -DCMAKE_OSX_ARCHITECTURES=arm64 \
  -DCMAKE_OSX_DEPLOYMENT_TARGET=15.0 -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF -DBUILD_APPS=OFF \
  -DBUILD_TESTING=OFF -DSVT_AV1_LTO=OFF -DMOBILE_BUILD=ON -DENABLE_SVE=OFF -DENABLE_SVE2=OFF \
  -DCMAKE_OUTPUT_DIRECTORY="$work/arm64" >"$work/arm64.log"
uv tool run --from cmake cmake --build "$work/arm64" --parallel 6 >>"$work/arm64.log"
strip -S "$work/arm64/libSvtAv1Enc.a"

mkdir -p "$work/include/SvtAv1Enc" "$work/universal"
cp "$work"/src/Source/API/*.h "$work/include/SvtAv1Enc/"
cat >"$work/include/SvtAv1Enc/module.modulemap" <<'MAP'
module SvtAv1Enc {
  header "EbSvtAv1Enc.h"
  export *
}
MAP
lipo -create "$work"/{arm64,x86_64}/libSvtAv1Enc.a -output "$work/universal/libSvtAv1Enc.a"

mkdir -p "$vendor"
rm -rf "$vendor/SvtAv1Enc.xcframework"
xcodebuild -create-xcframework -library "$work/universal/libSvtAv1Enc.a" -headers "$work/include" \
  -output "$vendor/SvtAv1Enc.xcframework"
cat "$work"/src/{LICENSE.md,PATENTS.md} >"$vendor/SVT-AV1-LICENSE.md"
echo "Built SVT-AV1 $version ($commit)"
