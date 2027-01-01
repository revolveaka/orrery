# Starts the real program and waits until its interface reports that it is running.
$ErrorActionPreference = 'Stop'; Set-Location "$PSScriptRoot/.."; New-Item -ItemType Directory evidence -Force | Out-Null
function Seen($t) { try { [bool](Select-String -Path "$logs/app-*.log" -Pattern $t -ErrorAction Stop) } catch { $false } }
$logs = Join-Path $env:LOCALAPPDATA 'Orrery/logs'; Remove-Item "$logs/app-*.log" -ErrorAction SilentlyContinue
New-Item -ItemType Directory (Join-Path $env:LOCALAPPDATA 'Orrery') -Force | Out-Null; '{"welcomed":true,"autoUpdate":false}' | Set-Content (Join-Path $env:LOCALAPPDATA 'Orrery/config.json')
$p = Start-Process (Resolve-Path out/Orrery.exe) -PassThru; $ok = $false
for ($i = 0; $i -lt 90 -and -not $ok -and -not $p.HasExited; $i++) { Start-Sleep 1; $ok = Seen 'Interface ready' }
Start-Sleep 6
try { Add-Type -AssemblyName System.Windows.Forms, System.Drawing; $b = [Windows.Forms.SystemInformation]::VirtualScreen; $m = New-Object Drawing.Bitmap $b.Width, $b.Height; $g = [Drawing.Graphics]::FromImage($m); $g.CopyFromScreen($b.Location, [Drawing.Point]::Empty, $b.Size); $m.Save("$PWD/evidence/window.png"); $s = New-Object IO.MemoryStream; $m.Save($s, [Drawing.Imaging.ImageFormat]::Jpeg); $t = [Convert]::ToBase64String($s.ToArray()); for ($k = 0; $k -lt $t.Length; $k += 4000) { "SHOT " + $t.Substring($k, [Math]::Min(4000, $t.Length - $k)) } } catch { "No screenshot: $_" }
Copy-Item "$logs/app-*.log" evidence -ErrorAction SilentlyContinue; Get-Content "$logs/app-*.log" -ErrorAction SilentlyContinue
# Close to the tray with the real X button, let it fall asleep, then open it again the way a second double-click does.
Add-Type 'using System; using System.Runtime.InteropServices; public static class W { [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l); [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h); [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out R r); public struct R { public int L, T, Rt, B; } }'
$p.Refresh(); $h = $p.MainWindowHandle; [W]::PostMessageW($h, 0x112, [IntPtr]0xF060, [IntPtr]::Zero) | Out-Null; Start-Sleep 12; $hid = -not [W]::IsWindowVisible($h); Start-Process (Resolve-Path out/Orrery.exe); Start-Sleep 8; $back = [W]::IsWindowVisible($h)
$r = New-Object W+R; [W]::GetWindowRect($h, [ref]$r) | Out-Null; $m = New-Object Drawing.Bitmap ($r.Rt - $r.L), ($r.B - $r.T); $g = [Drawing.Graphics]::FromImage($m); $g.CopyFromScreen($r.L, $r.T, 0, 0, $m.Size); $seen = @{}; for ($x = 20; $x -lt $m.Width - 20; $x += 9) { for ($y = 60; $y -lt $m.Height - 20; $y += 9) { $seen[$m.GetPixel($x, $y).ToArgb()] = 1 } }
$s = New-Object IO.MemoryStream; $m.Save($s, [Drawing.Imaging.ImageFormat]::Jpeg); $t = [Convert]::ToBase64String($s.ToArray()); for ($k = 0; $k -lt $t.Length; $k += 4000) { "REOPEN " + $t.Substring($k, [Math]::Min(4000, $t.Length - $k)) }
"Hidden by X: $hid. Visible again: $back. Different colours on screen: $($seen.Count)"; Get-Content "$logs/app-*.log"; $good = $hid -and $back -and $seen.Count -gt 100 -and (Seen 'Interface asleep: True')
if (-not $p.HasExited) { Stop-Process $p -Force }
if (-not $good) { throw 'Closing to the tray, sleeping or reopening did not work' }
Start-Sleep 3; $q = Start-Process (Resolve-Path out/Orrery.exe) '--tray' -PassThru; Start-Sleep 20; $q.Refresh(); $tray = -not $q.HasExited -and $q.MainWindowHandle -eq 0 -and (Seen 'Started in the tray'); if (-not $q.HasExited) { Stop-Process $q -Force }
# An older copy is sitting in the tray and the user opens the new one: the new one must win.
$od = New-Item -ItemType Directory testrun/older -Force; Invoke-WebRequest 'https://github.com/revolveaka/orrery/releases/download/v1.2.4/Orrery.exe' -OutFile "$od/Orrery.exe"; $o = Start-Process "$od/Orrery.exe" '--tray' -PassThru; Start-Sleep 12
$n = Start-Process (Resolve-Path out/Orrery.exe) -PassThru; Start-Sleep 22; $o.Refresh(); $n.Refresh(); $won = $o.HasExited -and -not $n.HasExited -and $n.MainWindowHandle -ne 0; "Old copy closed: $($o.HasExited). New copy running: $(-not $n.HasExited), window: $($n.MainWindowHandle)"; Get-Process Orrery -ErrorAction SilentlyContinue | Stop-Process -Force
if (-not $won) { throw 'The new copy did not replace the older one' }
if (-not $tray) { throw 'Starting in the tray opened a window or stopped' }
if (-not $ok) { throw 'The window never reported that it was running' }; 'The window opened and the interface is running.'
