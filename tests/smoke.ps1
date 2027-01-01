# Starts the real program and waits until its interface reports that it is running.
$ErrorActionPreference = 'Stop'; Set-Location "$PSScriptRoot/.."; New-Item -ItemType Directory evidence -Force | Out-Null
$logs = Join-Path $env:LOCALAPPDATA 'Orrery/logs'; Remove-Item "$logs/app-*.log" -ErrorAction SilentlyContinue
$p = Start-Process (Resolve-Path out/Orrery.exe) -PassThru; $ok = $false
for ($i = 0; $i -lt 90 -and -not $ok -and -not $p.HasExited; $i++) { Start-Sleep 1; $ok = [bool](Select-String -Path "$logs/app-*.log" -Pattern 'Interface ready' -ErrorAction SilentlyContinue) }
Start-Sleep 6
try { Add-Type -AssemblyName System.Windows.Forms, System.Drawing; $b = [Windows.Forms.SystemInformation]::VirtualScreen; $m = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($m); $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $m.Save("$PWD/evidence/window.png") } catch { "No screenshot: $_" }
Copy-Item "$logs/app-*.log" evidence -ErrorAction SilentlyContinue; Get-Content "$logs/app-*.log" -ErrorAction SilentlyContinue
if (-not $p.HasExited) { Stop-Process $p -Force }
if (-not $ok) { throw 'The window never reported that it was running' }; 'The window opened and the interface is running.'
