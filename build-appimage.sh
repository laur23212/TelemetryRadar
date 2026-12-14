#!/bin/bash
# Builds TelemetryRadar-x86_64.AppImage on an Ubuntu/Debian machine with Mono installed (mono-complete, mkbundle).
# The Mono runtime and libgdiplus are taken from Ubuntu 22.04 packages so the AppImage runs on glibc 2.35+ distros.
set -e
ROOT="$(cd "$(dirname "$0")" && pwd)"
WORK="${WORK:-/tmp/telemetry-radar-appimage}"
J="$WORK/jammy"; A="$WORK/AppDir"
"$ROOT/build.sh"

if [ ! -x "$J/root/usr/bin/mono-sgen" ]; then
  mkdir -p "$J/etc/apt/sources.list.d" "$J/etc/apt/preferences.d" "$J/var/lib/apt/lists/partial" "$J/var/cache/apt/archives/partial" "$J/var/lib/dpkg"
  touch "$J/var/lib/dpkg/status"
  K=/usr/share/keyrings/ubuntu-archive-keyring.gpg
  printf '%s\n' "deb [signed-by=$K] http://archive.ubuntu.com/ubuntu jammy main universe" \
                "deb [signed-by=$K] http://archive.ubuntu.com/ubuntu jammy-updates main universe" \
                "deb [signed-by=$K] http://security.ubuntu.com/ubuntu jammy-security main universe" > "$J/etc/apt/sources.list"
  O="-o Dir=$J -o Dir::Etc::sourcelist=$J/etc/apt/sources.list -o Dir::Etc::sourceparts=$J/etc/apt/sources.list.d -o Dir::State::status=$J/var/lib/dpkg/status -o APT::Architecture=amd64 -o Acquire::Languages=none"
  apt-get $O update
  apt-get $O install --download-only -y --no-install-recommends mono-runtime-sgen mono-runtime-common libgdiplus
  mkdir -p "$J/root"
  for d in "$J"/var/cache/apt/archives/*.deb; do dpkg-deb -x "$d" "$J/root"; done
fi

rm -rf "$A"; mkdir -p "$A/usr/bin" "$A/usr/lib"
mkbundle --simple --runtime "$J/root/usr/bin/mono-sgen" -o "$A/usr/bin/telemetry-radar" "$ROOT/bin/TelemetryRadar.exe" \
  --deps -L /usr/lib/mono/4.5 -L /usr/lib/mono/4.5/Facades --machine-config /etc/mono/4.5/machine.config --config "$ROOT/packaging/mono-config"

# Bundle libgdiplus + its libraries, but leave glibc, X11, fontconfig/freetype and other base libraries to the host.
EXCL='^(linux-vdso|ld-linux|libc\.so|libm\.so|libdl\.so|libpthread|librt\.so|libresolv|libgcc_s|libstdc\+\+|libX11|libxcb|libXau|libXdmcp|libXext|libXrender|libfontconfig|libfreetype|libexpat|libz\.so|libGL|libEGL|libdrm|libgbm|libbsd|libmd\.so|libuuid|libmount|libblkid|libbrotli|libbz2|libpng16)'
L="$J/libs"; rm -rf "$L"; mkdir -p "$L"
for f in "$J"/root/usr/lib/x86_64-linux-gnu/*.so* "$J"/root/lib/x86_64-linux-gnu/*.so* "$J"/root/usr/lib/*.so*; do
  b=$(basename "$f"); echo "$b" | grep -Eq "$EXCL" && continue; [ -e "$L/$b" ] || ln -s "$f" "$L/$b"; done
for lib in "$J/root/usr/lib/libgdiplus.so.0" "$J/root/usr/lib/libMonoPosixHelper.so" "$J/root/usr/lib/libmono-native.so"; do
  cp -L "$lib" "$A/usr/lib/"
  LD_LIBRARY_PATH="$L" ldd "$lib" | awk '/=>/ {print $1, $3}' | while read -r name path; do
    echo "$name" | grep -Eq "$EXCL" && continue
    case "$path" in "$L"/*) cp -L "$path" "$A/usr/lib/$name" ;; esac
  done
done
strip --strip-unneeded "$A"/usr/lib/*.so* 2>/dev/null || true

cp "$ROOT/packaging/AppRun" "$A/AppRun"; chmod +x "$A/AppRun"
cp "$ROOT/packaging/telemetry-radar.desktop" "$A/"
cp "$ROOT/packaging/telemetry-radar.png" "$A/"; ln -sf telemetry-radar.png "$A/.DirIcon"
mkdir -p "$A/usr/share/applications" "$A/usr/share/icons/hicolor/256x256/apps"
cp "$ROOT/packaging/telemetry-radar.desktop" "$A/usr/share/applications/"
cp "$ROOT/packaging/telemetry-radar.png" "$A/usr/share/icons/hicolor/256x256/apps/"

TOOL="$WORK/appimagetool"
[ -x "$TOOL" ] || { curl -sSL -o "$TOOL" https://github.com/AppImage/appimagetool/releases/download/continuous/appimagetool-x86_64.AppImage; chmod +x "$TOOL"; }
mkdir -p "$ROOT/bin"
ARCH=x86_64 APPIMAGE_EXTRACT_AND_RUN=1 "$TOOL" --no-appstream "$A" "$ROOT/bin/TelemetryRadar-x86_64.AppImage"
echo "Built $ROOT/bin/TelemetryRadar-x86_64.AppImage"
