#!/usr/bin/env bash
# Pack a Telemetry Radar AppImage as a Flatpak.
#   build_flatpak.sh <file.AppImage> <version> <output.flatpak>
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
. "$HERE/site.conf"
IMG="$(readlink -f "$1")"; VER="${2#v}"; OUT="$(readlink -m "$3")"
W=$(mktemp -d); trap 'rm -rf "$W"' EXIT

cp "$IMG" "$W/app.AppImage"; chmod +x "$W/app.AppImage"
(cd "$W" && ./app.AppImage --appimage-extract >/dev/null)

# Same as "flatpak build-init", which would need the large SDK installed
F="$W/build/files"
mkdir -p "$F/telemetry-radar" "$W/build/var"
cat > "$W/build/metadata" <<META
[Application]
name=$APP_ID
runtime=org.freedesktop.Platform/x86_64/26.08
sdk=org.freedesktop.Sdk/x86_64/26.08
META
cp -a "$W/squashfs-root/AppRun" "$W/squashfs-root/usr" "$F/telemetry-radar/"
rm -rf "$F/telemetry-radar/usr/share"
chmod -R u+rwX,go+rX "$F/telemetry-radar"
install -Dm755 "$HERE/telemetry-radar.sh" "$F/bin/telemetry-radar"
install -Dm644 "$HERE/../telemetry-radar.png" "$F/share/icons/hicolor/256x256/apps/$APP_ID.png"
install -d "$F/share/applications" "$F/share/metainfo"
sed "s/^Icon=.*/Icon=$APP_ID/" "$HERE/../telemetry-radar.desktop" > "$F/share/applications/$APP_ID.desktop"
sed -e "s/@VERSION@/$VER/" -e "s/@DATE@/$(date +%F)/" "$HERE/$APP_ID.metainfo.xml" > "$F/share/metainfo/$APP_ID.metainfo.xml"

# The listing that software managers show
C="$F/share/app-info"
install -Dm644 "$HERE/icon-128.png" "$C/icons/flatpak/128x128/$APP_ID.png"
mkdir -p "$C/xmls"
{ echo '<?xml version="1.0" encoding="UTF-8"?>'
  echo "<components version=\"1.0\" origin=\"$APP_ID\">"
  sed -e '/<?xml/d' -e '/<metadata_license>/d' \
    -e "s|</component>|  <icon type=\"cached\" width=\"128\" height=\"128\">$APP_ID.png</icon>\n  <categories><category>System</category><category>Security</category></categories>\n</component>|" \
    "$F/share/metainfo/$APP_ID.metainfo.xml"
  echo '</components>'; } | gzip -9n > "$C/xmls/$APP_ID.xml.gz"

flatpak build-finish --command=telemetry-radar --talk-name=org.freedesktop.Flatpak "$W/build"
flatpak build-export --arch=x86_64 --subject="Telemetry Radar $VER" "$W/repo" "$W/build" "$BRANCH"
mkdir -p "$(dirname "$OUT")"
flatpak build-bundle --arch=x86_64 --repo-url="$SITE_URL_DEFAULT/repo/" --gpg-keys="$HERE/signing-key.gpg" \
  --runtime-repo=https://dl.flathub.org/repo/flathub.flatpakrepo "$W/repo" "$OUT" "$APP_ID" "$BRANCH"
