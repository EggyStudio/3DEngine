#!/usr/bin/env bash
#
# Builds lavapipe, Mesa's Vulkan device on the CPU, from Mesa's source into build/tools/lavapipe,
# for the Linux job to name in VK_DRIVER_FILES.
#
# Ubuntu 24.04's own lavapipe, of Mesa 25.2.8, ends the process in the split cascades' kernel, so
# the engine makes no split stage on it (FaultsSplitTrace in GraphicsAdapterInfo.cs) and the suite
# drawn on it reads no indirect light. Mesa 26.3 runs that kernel, as the Windows job's lavapipe
# does. Lavapipe alone is built, with LLVM linked into it, so the library needs none of the
# runner's, and with X11's window system through xcb, though no job opens a display. Lavapipe
# offers VK_KHR_surface and VK_EXT_headless_surface only where a window system is built, and a
# window of SDL's offscreen driver, as the window tests open, draws through those two. X11's
# leases of a display are left out. The library is stripped of its symbols and its manifest names
# it by a path relative to itself, so the cache the workflow keeps by this file holds the device
# alone and serves from any folder.
#
# The build needs a C and C++ compiler, ninja, pkg-config, bison, flex, glslang's tools, Python's
# venv, and the headers of LLVM 18, Polly 18, libdrm, zstd, zlib, expat, xcb with its dri3,
# present, randr, shm, sync and xfixes parts, X11's xcb and xshmfence, which the Linux job installs
# from the image's packages. LLVM is linked into the library whole, and the static libraries
# Ubuntu's llvm-config names for it hold Polly's, which Ubuntu packs apart from LLVM's own. Mesa
# takes libdrm for any Vulkan driver on Linux, lavapipe alone too, and lavapipe's library links it
# and those of xcb, so a job that names that library installs them beside the loader.
# Meson and Mako come from PyPI into a venv of the build's own, since Mesa needs Meson 1.5 and the
# image has 1.3.
#
# The version and the source's checksum are pinned so a change of device comes in a commit, as
# the validation layer's does. Pass --force to build it again over what is there.
#
# Usage:
#   build/fetch-lavapipe.sh
#   build/fetch-lavapipe.sh --force
#
set -euo pipefail

VERSION="26.3.1"
SHA256="4e4e438eac7b840a9383988cbb7c08dad8041da544b9319fc26d319fa7348961"

BUILD_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
LVP_DIR="$BUILD_DIR/tools/lavapipe"
STAMP="$LVP_DIR/.version"
MANIFEST="$LVP_DIR/share/vulkan/icd.d/lvp_icd.x86_64.json"

if [[ "${1:-}" != "--force" && -f "$STAMP" && "$(cat "$STAMP")" == "$VERSION" ]]; then
    echo "==> lavapipe of Mesa $VERSION is already at $LVP_DIR"
    exit 0
fi

WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

echo "==> downloading Mesa $VERSION's source"
curl -fsSL --retry 3 -o "$WORK/mesa.tar.xz" "https://archive.mesa3d.org/mesa-$VERSION.tar.xz"
echo "$SHA256  $WORK/mesa.tar.xz" | sha256sum -c -
tar -xJf "$WORK/mesa.tar.xz" -C "$WORK"

python3 -m venv "$WORK/venv"
"$WORK/venv/bin/pip" install --quiet meson==1.7.0 mako==1.3.9 packaging==24.2 pyyaml==6.0.2
export PATH="$WORK/venv/bin:$PATH"

# The runner's image holds more than one LLVM, so the one whose headers and static libraries the
# job installs is named to Meson.
printf "[binaries]\nllvm-config = '%s'\n" "${LLVM_CONFIG:-llvm-config-18}" > "$WORK/native.ini"

echo "==> building lavapipe"
rm -rf "$LVP_DIR"
meson setup "$WORK/out" "$WORK/mesa-$VERSION" --native-file "$WORK/native.ini" \
    --prefix "$LVP_DIR" --libdir lib \
    --buildtype release -Db_ndebug=true \
    -Dvulkan-drivers=swrast -Dgallium-drivers= -Dplatforms=x11 -Dxlib-lease=disabled \
    -Dopengl=false -Dglx=disabled \
    -Degl=disabled -Dgbm=disabled -Dgles1=disabled -Dgles2=disabled -Dvideo-codecs= \
    -Dllvm=enabled -Dshared-llvm=disabled -Dzstd=enabled -Dshader-cache=enabled \
    -Dvalgrind=disabled -Dlibunwind=disabled -Dlmsensors=disabled -Dxmlconfig=disabled
ninja -C "$WORK/out" install

strip --strip-unneeded "$LVP_DIR/lib/libvulkan_lvp.so"
python3 -I - "$MANIFEST" <<'EOF'
import json, sys
path = sys.argv[1]
manifest = json.load(open(path))
manifest["ICD"]["library_path"] = "../../../lib/libvulkan_lvp.so"
json.dump(manifest, open(path, "w"), indent=4)
EOF
echo "$VERSION" > "$STAMP"
echo "==> lavapipe's manifest is $MANIFEST"
