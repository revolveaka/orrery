#!/bin/bash
# Cross-build used to produce the shipped Orrery.exe (Linux, .NET SDK + Mono reference assemblies).
set -e; cd "$(dirname "$0")"; A=/usr/lib/mono/4.8-api; CSC=$(ls /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll | tail -1); mkdir -p out ui
R=""; for d in mscorlib System System.Core System.Drawing System.Windows.Forms System.Management System.ServiceProcess System.Security System.IO.Compression; do R="$R -r:$A/$d.dll"; done
RES=""; for f in lib/*.dll; do RES="$RES -resource:$f,lib/$(basename $f)"; done; while read -r f; do RES="$RES -resource:$f,$f"; done < <(find ui -type f)
ICON=""; [ -f src/orrery.ico ] && ICON="-win32icon:src/orrery.ico"
dotnet $CSC -nologo -noconfig -nostdlib -deterministic -optimize+ -target:winexe -platform:x64 -langversion:7.3 -warn:4 -nowarn:1701,1702,0618 -win32manifest:src/app.manifest $ICON $R -r:lib/Microsoft.Web.WebView2.Core.dll -r:lib/Microsoft.Web.WebView2.WinForms.dll $RES -out:out/Orrery.exe $(find src -name '*.cs')
ls -la out/Orrery.exe
