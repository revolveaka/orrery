#!/bin/bash
# Runs the shipped binary's engine on CoreCLR for Windows under Wine.
cd "$(dirname "$0")/.."; W=/home/claude/t/run; mkdir -p $W; cp out/Orrery.exe $W/; A=/usr/lib/mono/4.8-api; CSC=$(ls /usr/lib/dotnet/sdk/*/Roslyn/bincore/csc.dll|tail -1)
for k in old good crash hang; do D=""; [ $k = crash ] && D=-DCRASH; [ $k = hang ] && D=-DHANG; x86_64-w64-mingw32-gcc -DKIND=$k $D tests/upd/dummy.c -o $W/$k.exe; done
dotnet $CSC -nologo -noconfig -nostdlib -langversion:7.3 -platform:x64 -r:$A/mscorlib.dll -r:$A/System.dll -r:$A/System.Core.dll -r:out/Orrery.exe -out:$W/tests.exe tests/EngineTests.cs || exit 1
echo '{"runtimeOptions":{"framework":{"name":"Microsoft.NETCore.App","version":"3.1.23"}}}' | tee $W/Orrery.runtimeconfig.json > $W/tests.runtimeconfig.json; cd $W
WINEDEBUG=-all WINEDLLOVERRIDES="mscoree=;mshtml=" ORRERY_JENNY_ZIP=${ORRERY_JENNY_ZIP:+$(winepath -w $ORRERY_JENNY_ZIP 2>/dev/null)} ORRERY_VOICE_ZIP=${ORRERY_VOICE_ZIP:+$(winepath -w $ORRERY_VOICE_ZIP 2>/dev/null)} timeout 400 wine /home/claude/t/rt/dotnetcore2/bin/dotnet.exe exec tests.exe 2>&1 | tr -d '\r'
