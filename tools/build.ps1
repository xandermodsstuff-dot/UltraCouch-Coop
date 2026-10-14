# Builds the plugin and installs it into the r2modman "Splitscreen" profile.
#   tools\build.ps1             build and install
#   tools\build.ps1 -NoInstall  build only
# Close ULTRAKILL first: it locks the installed DLL.
param(
    [switch] $NoInstall
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$running = Get-Process -Name 'ULTRAKILL' -ErrorAction SilentlyContinue
if ($running -and -not $NoInstall) {
    Write-Host "ULTRAKILL is running (pid $($running[0].Id)); close it first, it locks the plugin DLL."
    exit 2
}
$extra = @()
if ($NoInstall) { $extra += '-p:NoInstall=true' }
dotnet build (Join-Path $root 'UltrakillSplitscreen.csproj') -c Release -nologo -v q @extra
if ($LASTEXITCODE -ne 0) { throw "build failed ($LASTEXITCODE)" }
