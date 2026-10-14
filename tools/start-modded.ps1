# Starts ULTRAKILL with the r2modman "Splitscreen" profile, the same way r2modman's "Start modded" button does.
#
# r2modman runs:  steam.exe -applaunch 1229490 --doorstop-enabled true --doorstop-target-assembly <profile>\BepInEx\core\BepInEx.Preloader.dll
# (seen in %APPDATA%\r2modmanPlus-local\log.txt). That needs r2modman's Doorstop proxy (winhttp.dll +
# doorstop_config.ini) in the game folder. r2modman puts it there itself; this script never copies anything into
# the game folder. If the proxy there doesn't match the profile's, it stops and asks for one "Start modded" click.
#
# Prints the PID of ULTRAKILL.exe once it is running, so tests can stop it by exact PID.

param(
    [int]$WaitSeconds = 90
)

$ErrorActionPreference = 'Stop'
$profileDir = Join-Path $env:APPDATA 'r2modmanPlus-local\ULTRAKILL\profiles\Splitscreen'
$gameDir = if ($env:ULTRAKILL) { $env:ULTRAKILL } else { 'D:\SteamLibrary\steamapps\common\ULTRAKILL' }
$preloader = Join-Path $profileDir 'BepInEx\core\BepInEx.Preloader.dll'
$logFile = Join-Path $profileDir 'BepInEx\LogOutput.log'

if (-not (Test-Path $preloader)) {
    Write-Error "The r2modman profile 'Splitscreen' has no BepInEx: $preloader"
}

foreach ($name in 'winhttp.dll', 'doorstop_config.ini') {
    $mine = Join-Path $profileDir $name
    $theirs = Join-Path $gameDir $name
    if (-not (Test-Path $theirs) -or (Get-FileHash $mine).Hash -ne (Get-FileHash $theirs).Hash) {
        Write-Host "NEEDS_R2MODMAN: the game folder's $name isn't the Splitscreen profile's."
        Write-Host "Open r2modman, pick the Splitscreen profile and click 'Start modded' once."
        exit 2
    }
}

$running = Get-Process -Name 'ULTRAKILL' -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "ALREADY_RUNNING pid=$($running[0].Id)"
    exit 3
}

$steam = (Get-ItemProperty 'HKCU:\Software\Valve\Steam' -Name SteamExe -ErrorAction SilentlyContinue).SteamExe
if (-not $steam) { $steam = 'C:\Program Files (x86)\Steam\steam.exe' }

$started = Get-Date
Start-Process -FilePath $steam -ArgumentList @(
    '-applaunch', '1229490',
    '--doorstop-enabled', 'true',
    '--doorstop-target-assembly', "`"$preloader`""
)

$deadline = $started.AddSeconds($WaitSeconds)
while ((Get-Date) -lt $deadline) {
    $proc = Get-Process -Name 'ULTRAKILL' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($proc -and (Test-Path $logFile) -and (Get-Item $logFile).LastWriteTime -gt $started) {
        Write-Host "STARTED pid=$($proc.Id) log=$logFile"
        exit 0
    }
    Start-Sleep -Milliseconds 500
}
Write-Host "TIMEOUT: ULTRAKILL didn't start with BepInEx within $WaitSeconds s."
exit 1
