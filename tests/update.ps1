# Installs the previous release, closes its window to the tray like a user would and expects it to update itself to $new.
param([string]$new)
$ErrorActionPreference = 'Stop'; Set-Location "$PSScriptRoot/.."
$prev = gh api "repos/$env:GITHUB_REPOSITORY/releases" --jq '.[] | select(.draft|not) | .tag_name' | Where-Object { $_ -match '^v\d' } | Where-Object { [version]$_.TrimStart('v') -lt [version]$new } | Sort-Object { [version]$_.TrimStart('v') } -Descending | Select-Object -First 1
if (-not $prev) { 'There is no earlier version to update from.'; exit 0 }
Add-Type 'using System; using System.Runtime.InteropServices; public static class W { [DllImport("user32.dll")] public static extern bool PostMessageW(IntPtr h, uint m, IntPtr w, IntPtr l); }' # the X button sends SC_CLOSE, which is not the same as Process.CloseMainWindow
function Seen($t) { try { [bool](Select-String -Path "$data/logs/app-*.log" -Pattern $t -ErrorAction Stop) } catch { $false } }
$dir = 'testrun/app'; New-Item -ItemType Directory $dir -Force | Out-Null; gh release download $prev --repo $env:GITHUB_REPOSITORY --pattern Orrery.exe --dir $dir; $exe = (Resolve-Path "$dir/Orrery.exe").Path
$data = Join-Path $env:LOCALAPPDATA 'Orrery'; New-Item -ItemType Directory $data -Force | Out-Null; '{"welcomed":true,"autoUpdate":true,"voiceOn":false}' | Set-Content "$data/config.json"
"Installed $((Get-Item $exe).VersionInfo.FileVersion), waiting for $new"; $p = Start-Process $exe -PassThru; for ($i = 0; $i -lt 60 -and -not (Seen 'Interface ready'); $i++) { Start-Sleep 1 }; $p.Refresh(); "Clicking the X on window $($p.MainWindowHandle): $([W]::PostMessageW($p.MainWindowHandle, 0x112, [IntPtr]0xF060, [IntPtr]::Zero))"; $t0 = Get-Date; $ok = $false
while (-not $ok -and ((Get-Date) - $t0).TotalMinutes -lt 8) { Start-Sleep 5; $ok = (Test-Path $exe) -and (Get-Item $exe).VersionInfo.FileVersion -eq "$new.0" -and (Seen "Updated to $new") }
Start-Sleep 20; Get-Content "$data/logs/app-*.log"; $run = @(Get-Process Orrery -ErrorAction SilentlyContinue)
"Took $([int]((Get-Date) - $t0).TotalSeconds) s. Running: $($run.Count) copy, version $($run[0].MainModule.FileVersionInfo.FileVersion). Left behind: $((Get-ChildItem $dir -Exclude Orrery.exe).Name -join ', ')"
if (-not $ok) { throw 'The installed copy did not update itself' }; if ($run.Count -ne 1) { throw "Expected one running copy, found $($run.Count)" }; if (Test-Path "$exe.old") { throw 'The old version was not tidied away' }
Stop-Process -Name Orrery -Force; 'The installed copy updated itself.'
