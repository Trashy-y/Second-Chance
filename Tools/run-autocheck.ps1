# Unattended Second Chance live check (v0.7.87+).
# Runs the game in a small window on the right half of the screen, without
# taking focus, executes a sc_autocheck script inside the mod, then restores
# the saves, RunSeed and Unity's screen settings exactly as they were.
#   .\run-autocheck.ps1 -Script checks\arch.txt -Out ..\Verification\v0787
param(
    [Parameter(Mandatory)] [string] $Script,
    [Parameter(Mandatory)] [string] $Out,
    [int] $Width = 1280, [int] $Height = 720,
    [ValidateSet('right', 'left')] [string] $Side = 'right',
    [int] $TimeoutMinutes = 12
)
$ErrorActionPreference = 'Stop'
$game = 'C:\Program Files (x86)\Steam\steamapps\common\Risk of Rain 2\Risk of Rain 2.exe'
$profile = 'C:\Users\evolu\AppData\Roaming\Thunderstore Mod Manager\DataFolder\RiskOfRain2\profiles\SecondChance-ContourTest\BepInEx'
$saves = 'C:\Users\evolu\Documents\Codex\2026-10-28\i-m-continuing-development-of-my\work\contour-game-profile\saves\ProperSave\Saves'
$cfg = Join-Path $profile 'config\com.secondchance.ror2.cfg'
$screenKey = 'HKCU\Software\Hopoo Games, LLC\Risk of Rain 2'

if (Get-Process -Name 'Risk of Rain 2' -ErrorAction SilentlyContinue) { throw 'GAME RUNNING' }
# The game needs about 4 GB of graphics memory. With another program holding
# the card (2026-12-18: a local AI model server, 8.5 of 10 GB) the driver
# reset itself, which hits that program too, and no profile ever signed in.
$gpuFree = try { [int](& nvidia-smi --query-gpu=memory.free --format=csv,noheader,nounits 2>$null | Select-Object -First 1) } catch { 0 }
if ($gpuFree -gt 0 -and $gpuFree -lt 4000) { throw "GRAPHICS CARD BUSY: only $gpuFree MB free; not starting the game" }
$Out = [IO.Path]::GetFullPath($Out)
New-Item -ItemType Directory -Force $Out | Out-Null

# 1) Back up everything the run can change.
$backup = Join-Path $Out 'saves-backup'
New-Item -ItemType Directory -Force $backup | Out-Null
$before = @{}
Get-ChildItem $saves -File | ForEach-Object { Copy-Item $_.FullName $backup -Force; $before[$_.Name] = (Get-FileHash $_.FullName).Hash }
$cfgBefore = [IO.File]::ReadAllText($cfg)
Copy-Item $cfg (Join-Path $backup 'com.secondchance.ror2.cfg') -Force
$regFile = Join-Path $backup 'screen-settings.reg'
reg export $screenKey $regFile /y | Out-Null

# 1b) Play on the test profile, never the user's own (2026-12-02: the user has
# DLC stages they have not visited yet). The game opens the profile named in
# UserProfiles\config.cfg; switch it to SecondChanceContourTest for this run.
$profiles = 'C:\Program Files (x86)\Steam\userdata\323620366\632360\remote\UserProfiles'
$profileCfg = Join-Path $profiles 'config.cfg'
$testProfile = '2d31bcad-2122-47f9-9930-1d79dfcfc370'
$profileCfgBefore = [IO.File]::ReadAllText($profileCfg)
if ($profileCfgBefore -notmatch 'user_profile_main ([0-9a-f-]+)') { throw 'no user_profile_main in UserProfiles\config.cfg' }
$mainProfile = $Matches[1]
if (-not (Test-Path (Join-Path $profiles "$testProfile.xml"))) { throw 'test profile missing' }
$mainXml = Join-Path $profiles "$mainProfile.xml"
$mainHash = if ($mainProfile -ne $testProfile) { (Get-FileHash $mainXml).Hash } else { $null }
Copy-Item $profileCfg (Join-Path $backup 'UserProfiles-config.cfg') -Force
if ($mainProfile -ne $testProfile) { Copy-Item $mainXml (Join-Path $backup "main-profile-$mainProfile.xml") -Force }
[IO.File]::WriteAllText($profileCfg, ($profileCfgBefore -replace 'user_profile_main [0-9a-f-]+', "user_profile_main $testProfile"))

# 2) Hand the script to the mod (it renames the file once read).
$lines = @("out $Out") + (Get-Content $Script)
Set-Content -Path (Join-Path $profile 'sc_autocheck.txt') -Value $lines -Encoding UTF8

# 3) Launch minimized, then place the window beside the user's apps without activating it.
Add-Type @'
using System; using System.Runtime.InteropServices;
public static class Win {
  [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
  [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
}
'@
Add-Type -AssemblyName System.Windows.Forms
$area = [System.Windows.Forms.Screen]::PrimaryScreen.WorkingArea
$x = if ($Side -eq 'right') { $area.X + $area.Width - $Width } else { $area.X }
$y = $area.Y + [Math]::Max(0, [int](($area.Height - $Height) / 2))
$preloader = Join-Path $profile 'core\BepInEx.Preloader.dll'
$started = Get-Date
$proc = Start-Process -FilePath $game -WindowStyle Minimized -PassThru -ArgumentList @(
    '--doorstop-enabled', 'true', '--doorstop-target-assembly', "`"$preloader`"",
    '-screen-fullscreen', '0', '-screen-width', "$Width", '-screen-height', "$Height")
$placed = 0
$deadline = $started.AddMinutes($TimeoutMinutes)
while (-not $proc.HasExited) {
    if ((Get-Date) -gt $deadline) { "TIMEOUT: stopping the game"; Stop-Process -Id $proc.Id -Force; break }
    $running = Get-Process -Id $proc.Id -ErrorAction SilentlyContinue
    # Unity resizes the window a few times while loading; keep re-placing it
    # for the first two minutes. 0x0010 = no activate, 0x0040 = show.
    if ($running -and $running.MainWindowHandle -ne 0 -and ((Get-Date) - $started).TotalSeconds -lt 120) {
        [Win]::ShowWindow($running.MainWindowHandle, 4) | Out-Null   # SW_SHOWNOACTIVATE
        [Win]::SetWindowPos($running.MainWindowHandle, [IntPtr]::Zero, $x, $y, $Width, $Height, 0x0010 -bor 0x0040) | Out-Null
        $placed++
    }
    Start-Sleep -Seconds 1
    $proc.Refresh()
}
"game exited after $([int]((Get-Date) - $started).TotalSeconds)s (window placed $placed times)"

# 4) Restore and verify.
Start-Sleep -Seconds 1
foreach ($name in $before.Keys) { Copy-Item (Join-Path $backup $name) $saves -Force }
Get-ChildItem $saves -File | Where-Object { -not $before.ContainsKey($_.Name) } | ForEach-Object {
    Move-Item $_.FullName (Join-Path $Out ("new-save-" + $_.Name)) -Force }
$ok = $true
foreach ($name in $before.Keys) {
    $hash = (Get-FileHash (Join-Path $saves $name)).Hash
    if ($hash -ne $before[$name]) { $ok = $false; "SAVE MISMATCH $name" }
}
[IO.File]::WriteAllText($cfg, $cfgBefore)
[IO.File]::WriteAllText($profileCfg, $profileCfgBefore)
if ($mainHash) {
    if ((Get-FileHash $mainXml).Hash -ne $mainHash) {
        Copy-Item (Join-Path $backup "main-profile-$mainProfile.xml") $mainXml -Force
        "MAIN PROFILE CHANGED during the run: restored from backup"
    } else { "main profile untouched (run used the test profile)" }
}
reg import $regFile 2>$null
"saves restored: $ok; config and screen settings restored"
Remove-Item (Join-Path $profile 'sc_autocheck.txt') -ErrorAction SilentlyContinue
$results = Join-Path $Out 'results.txt'
if (Test-Path $results) { Get-Content $results } else { 'NO RESULTS (the script did not start; see BepInEx\LogOutput.log)' }
