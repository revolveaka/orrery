# Runs the engine tests on real Windows. Used by the release pipeline.
$ErrorActionPreference = 'Stop'; Set-Location "$PSScriptRoot/.."; $w = 'testrun'
dotnet build tests/EngineTests.csproj -c Release -o $w; if ($LASTEXITCODE) { throw 'The tests did not compile' }
Copy-Item out/Orrery.exe $w -Force
foreach ($k in @{ n = 'old' }, @{ n = 'good' }, @{ n = 'crash'; d = '-DCRASH' }, @{ n = 'hang'; d = '-DHANG' }) { $a = @("-DKIND=$($k.n)"); if ($k.d) { $a += $k.d }; gcc @a tests/upd/dummy.c -o "$w/$($k.n).exe"; if ($LASTEXITCODE) { throw 'gcc failed' } }
'#include <windows.h>', 'int main(){Sleep(60000);return 0;}' | Set-Content "$w/g.c"; gcc "$w/g.c" -o "$w/TestGame.exe"
New-Item -ItemType Directory voicezip -Force | Out-Null; Invoke-WebRequest 'https://github.com/revolveaka/orrery/releases/download/voice-1/Orrery-voice.zip' -OutFile voicezip/pack.zip; $env:ORRERY_VOICE_ZIP = (Resolve-Path voicezip/pack.zip).Path; Invoke-WebRequest 'https://github.com/revolveaka/orrery/releases/download/voice-jenny-1/Orrery-voice-jenny.zip' -OutFile voicezip/jenny.zip; $env:ORRERY_JENNY_ZIP = (Resolve-Path voicezip/jenny.zip).Path
Push-Location $w; try { & ./tests.exe | Tee-Object -Variable out; $code = $LASTEXITCODE } finally { Pop-Location }
New-Item -ItemType Directory evidence -Force | Out-Null; $out | Set-Content evidence/tests.txt
if ($code) { throw "$code engine test(s) failed" }
