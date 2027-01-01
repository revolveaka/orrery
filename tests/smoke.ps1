# Starts the real program and waits until its interface reports that it is running.
$ErrorActionPreference = 'Stop'; Set-Location "$PSScriptRoot/.."; New-Item -ItemType Directory evidence -Force | Out-Null
$logs = Join-Path $env:LOCALAPPDATA 'Orrery/logs'; Remove-Item "$logs/app-*.log" -ErrorAction SilentlyContinue
New-Item -ItemType Directory (Join-Path $env:LOCALAPPDATA 'Orrery') -Force | Out-Null; '{"welcomed":true,"autoUpdate":false}' | Set-Content (Join-Path $env:LOCALAPPDATA 'Orrery/config.json')
$p = Start-Process (Resolve-Path out/Orrery.exe) -PassThru; $ok = $false
for ($i = 0; $i -lt 90 -and -not $ok -and -not $p.HasExited; $i++) { Start-Sleep 1; $ok = [bool](Select-String -Path "$logs/app-*.log" -Pattern 'Interface ready' -ErrorAction SilentlyContinue) }
Start-Sleep 6
try { Add-Type -AssemblyName System.Windows.Forms, System.Drawing; $b = [Windows.Forms.SystemInformation]::VirtualScreen; $m = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($m); $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $m.Save("$PWD/evidence/window.png"); $s = New-Object IO.MemoryStream; $m.Save($s, [Drawing.Imaging.ImageFormat]::Jpeg); $t = [Convert]::ToBase64String($s.ToArray()); for ($k = 0; $k -lt $t.Length; $k += 4000) { "SHOT " + $t.Substring($k, [Math]::Min(4000, $t.Length - $k)) } } catch { "No screenshot: $_" }
Copy-Item "$logs/app-*.log" evidence -ErrorAction SilentlyContinue; Get-Content "$logs/app-*.log" -ErrorAction SilentlyContinue
if (-not $p.HasExited) { Stop-Process $p -Force }
Start-Sleep 3; $q = Start-Process (Resolve-Path out/Orrery.exe) '--tray' -PassThru; Start-Sleep 20; $q.Refresh(); $tray = -not $q.HasExited -and $q.MainWindowHandle -eq 0 -and [bool](Select-String -Path "$logs/app-*.log" -Pattern 'Started in the tray'); if (-not $q.HasExited) { Stop-Process $q -Force }
if (-not $tray) { throw 'Starting in the tray opened a window or stopped' }
if (-not $ok) { throw 'The window never reported that it was running' }; 'The window opened and the interface is running.'
