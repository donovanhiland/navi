#!/bin/bash
# Builds Packages/NaviRecording/Vendor/SvtAv1Enc.xcframework, the AV1 encoder behind "Small file".
#
#   scripts/build-svt-av1.sh
#
# Needs Xcode, git, and uv (it fetches cmake and ninja for this run only). The Apple silicon half
# uses the NEON code. The Intel half is plain C and only there to link: Navi hides the button on Intel.
set -euo pipefail
version=v4.3.0
commit=e3d63405f9ba8219913a7276c2c47d10e5d022fe
vendor=$(cd "$(dirname "$0")/.." && pwd)/Packages/NaviRecording/Vendor
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

git -c advice.detachedHead=false clone -q --depth 1 -b "$version" https://gitlab.com/AOMediaCodec/SVT-AV1.git "$work/src"
[ "$(git -C "$work/src" rev-parse HEAD)" = "$commit" ] || { echo "$version is not $commit" >&2; exit 1; }

build() {
  local arch=$1
  shift
  uv tool run --with ninja --from cmake cmake -S "$work/src" -B "$work/$arch" -G Ninja \
    -DCMAKE_MAKE_PROGRAM="$(uv tool run --from ninja python -c 'import ninja, os; print(os.path.join(ninja.BIN_DIR, "ninja"))')" \
    -DCMAKE_SYSTEM_NAME=Darwin -DCMAKE_SYSTEM_PROCESSOR="$arch" -DCMAKE_OSX_ARCHITECTURES="$arch" \
    -DCMAKE_OSX_DEPLOYMENT_TARGET=15.0 -DCMAKE_BUILD_TYPE=Release -DBUILD_SHARED_LIBS=OFF -DBUILD_APPS=OFF \
    -DBUILD_TESTING=OFF -DSVT_AV1_LTO=OFF -DCMAKE_OUTPUT_DIRECTORY="$work/$arch/out" "$@" >"$work/$arch.log"
  uv tool run --from cmake cmake --build "$work/$arch" --parallel 6 >>"$work/$arch.log"
  strip -S "$work/$arch/out/libSvtAv1Enc.a"
}

build arm64
build x86_64 -DCOMPILE_C_ONLY=ON

mkdir -p "$work/include/SvtAv1Enc" "$work/universal"
cp "$work"/src/Source/API/*.h "$work/include/SvtAv1Enc/"
cat >"$work/include/SvtAv1Enc/module.modulemap" <<'MAP'
module SvtAv1Enc {
  header "EbSvtAv1Enc.h"
  export *
}
MAP
lipo -create "$work"/{arm64,x86_64}/out/libSvtAv1Enc.a -output "$work/universal/libSvtAv1Enc.a"

mkdir -p "$vendor"
rm -rf "$vendor/SvtAv1Enc.xcframework"
xcodebuild -create-xcframework -library "$work/universal/libSvtAv1Enc.a" -headers "$work/include" \
  -output "$vendor/SvtAv1Enc.xcframework"
cat "$work"/src/{LICENSE.md,PATENTS.md} >"$vendor/SVT-AV1-LICENSE.md"
echo "Built SVT-AV1 $version ($commit)"
