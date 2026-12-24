#!/bin/sh
# Telemetry Radar has to see every program on the computer, which a Flatpak sandbox hides.
# So this only starts the app outside the sandbox, from the folder Flatpak installed it in.
APP=$(sed -n 's/^app-path=//p' /.flatpak-info)
if [ -z "$APP" ]; then echo "Can't find where Telemetry Radar is installed." >&2; exit 1; fi
exec flatpak-spawn --host --watch-bus "$APP/telemetry-radar/AppRun" "$@"
