# Builds dist\Hotspot switch.exe. Requires the .NET 8 SDK (dotnet on PATH or in %LOCALAPPDATA%\Microsoft\dotnet).
$ErrorActionPreference = 'Stop'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue).Source
$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
if (Test-Path $userDotnet) {
    $hasSdk = $dotnet -and (& $dotnet --list-sdks)
    if (-not $hasSdk) { $dotnet = $userDotnet }
}
if (-not $dotnet) { throw 'Nenašiel sa .NET SDK. Pozri README.md, časť Zostavenie.' }

& $dotnet publish (Join-Path $PSScriptRoot 'H2SHotspot\H2SHotspot.csproj') -c Release -o (Join-Path $PSScriptRoot 'dist') -nologo
if ($LASTEXITCODE -ne 0) { throw "Build zlyhal ($LASTEXITCODE)." }
Write-Host "Hotovo: $(Join-Path $PSScriptRoot 'dist\Hotspot switch.exe')"
