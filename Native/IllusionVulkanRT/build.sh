#!/bin/sh
# Builds the plugin, and copies it into a Unity project's plugin folder if one is given: ./build.sh [Assets/.../x86_64]
set -e
cd "$(dirname "$0")"
cmake -S . -B build -G Ninja -DCMAKE_BUILD_TYPE=RelWithDebInfo >/dev/null
cmake --build build
[ -n "$1" ] || exit 0
mkdir -p "$1"
# Rename into place: overwriting the file a running editor has mapped crashes it with SIGBUS.
cp build/GfxPluginIllusionVulkanRT.so "$1/.GfxPluginIllusionVulkanRT.so.tmp"
mv -f "$1/.GfxPluginIllusionVulkanRT.so.tmp" "$1/GfxPluginIllusionVulkanRT.so"
echo "Copied to $1"
