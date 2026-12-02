# Builds PsCircle, installs it to %LOCALAPPDATA%\PsCircle\bin, registers it to run at logon
# and starts the daemon. Re-run after changing the source.
#
#   powershell -ExecutionPolicy Bypass -File install.ps1            # build + install + start
#   powershell -ExecutionPolicy Bypass -File install.ps1 -NoStart   # build + install only
#   powershell -ExecutionPolicy Bypass -File install.ps1 -Uninstall # stop daemon, remove startup shortcut

param(
    [switch]$NoStart,
    [switch]$Uninstall
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$installDir = Join-Path $env:LOCALAPPDATA "PsCircle\bin"
$exe = Join-Path $installDir "PsCircle.exe"

# Prefer a machine-wide dotnet, fall back to the user-local one from dotnet-install.ps1
$dotnet = Get-Command dotnet.exe -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source
if (-not $dotnet -or -not (& $dotnet --list-sdks 2>$null)) {
    $dotnet = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
}
if (-not (Test-Path $dotnet)) {
    throw "No .NET SDK found. Install one with: winget install Microsoft.DotNet.SDK.10  (or run dotnet-install.ps1 -Channel 10.0)"
}

function Stop-Daemon {
    Get-Process -Name PsCircle -ErrorAction SilentlyContinue | ForEach-Object {
        Write-Host "stopping PsCircle (pid $($_.Id))"
        $_ | Stop-Process -Force
    }
    Start-Sleep -Milliseconds 500
}

if ($Uninstall) {
    Stop-Daemon
    if (Test-Path $exe) { & $exe --uninstall-startup }
    Write-Host "PsCircle stopped and removed from startup. Files left in $installDir and %LOCALAPPDATA%\PsCircle."
    exit 0
}

Write-Host "building with $dotnet"
& $dotnet publish (Join-Path $root "PsCircle.csproj") -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o (Join-Path $root "bin\publish")
if ($LASTEXITCODE -ne 0) { throw "build failed" }

Stop-Daemon
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item (Join-Path $root "bin\publish\*") $installDir -Recurse -Force
Write-Host "installed to $installDir"

# Colour themes for `PsCircle.exe --theme <name>` (or copy one over pscircle.json).
$themesDir = Join-Path $env:LOCALAPPDATA "PsCircle\themes"
New-Item -ItemType Directory -Force -Path $themesDir | Out-Null
Copy-Item (Join-Path $root "themes\*.json") $themesDir -Force
Write-Host "themes installed to $themesDir"

& $exe --install-startup

if (-not $NoStart) {
    Start-Process -FilePath $exe -ArgumentList "--daemon" -WindowStyle Hidden
    Write-Host "daemon started; log at $env:LOCALAPPDATA\PsCircle\pscircle.log"
}
