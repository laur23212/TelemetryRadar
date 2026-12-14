#!/bin/sh
# Builds TelemetryRadar.exe (.NET Framework 4.7.2+, runs on Windows 10/11 without installing anything).
# Works with Mono's mcs on Linux/macOS, or csc.exe on Windows.
set -e
cd "$(dirname "$0")/src"
mkdir -p ../bin
mcs -target:winexe -out:../bin/TelemetryRadar.exe -optimize+ -sdk:4.5 \
  -win32manifest:app.manifest -win32icon:app.ico -resource:app.ico,TelemetryRadar.app.ico \
  -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll \
  -r:System.Management.dll -r:System.ServiceProcess.dll -r:System.Web.Extensions.dll -r:Microsoft.CSharp.dll \
  *.cs
cp App.config ../bin/TelemetryRadar.exe.config
echo "Built ../bin/TelemetryRadar.exe"
