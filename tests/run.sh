#!/bin/sh
# Tests the hidden compute detection with made-up computers. Needs Mono, like build.sh.
set -e
cd "$(dirname "$0")/.."
mkdir -p bin
mcs -out:bin/ComputeTests.exe -main:TelemetryRadar.ComputeTests -sdk:4.5 -nowarn:219,1690 \
  -r:System.dll -r:System.Core.dll -r:System.Drawing.dll -r:System.Windows.Forms.dll \
  -r:System.Management.dll -r:System.ServiceProcess.dll -r:System.Web.Extensions.dll -r:Microsoft.CSharp.dll \
  src/*.cs tests/*.cs
mono bin/ComputeTests.exe
