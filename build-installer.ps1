<#
.SYNOPSIS
  Builds Setup.exe for Ricochet.

.DESCRIPTION
  Publishes the app fully self-contained (its own .NET runtime and its own
  Windows App SDK) and wraps it with Velopack, giving a per-user installer
  that needs no administrator rights and no prerequisites.

  Two things are load bearing:
    EnableMsixTooling      must stay true in the csproj even though nothing
                           is packaged as MSIX, or publish drops the
                           compiled XAML and the app dies on launch.
    self-contained         both halves: --self-contained for .NET and
                           WindowsAppSDKSelfContained for WinUI.

  Usage:
      pwsh ./build-installer.ps1
      pwsh ./build-installer.ps1 -Version 1.1.0 -Runtime win-arm64
#>
param(
  [string]$Version = "1.0.1",
  [ValidateSet("win-x64", "win-arm64")]
  [string]$Runtime = "win-x64",
  # Skip launching the published build (CI has no desktop to show it on).
  [switch]$NoSmokeTest
)

# Continue, not Stop: Windows PowerShell 5.1 turns dotnet's ordinary stderr
# progress into errors. Each step is checked by what it produced instead.
$ErrorActionPreference = 'Continue'

$root = $PSScriptRoot
$project = Join-Path $root "src\Ricochet.App"
$publish = Join-Path $root "publish\$Runtime"
$output = Join-Path $root "publish\installer"
$platform = if ($Runtime -eq "win-arm64") { "ARM64" } else { "x64" }

function Test-DotnetSdk($exe) {
  if (-not (Test-Path $exe)) { return $false }
  return [bool](& $exe --list-sdks 2>$null)
}

# A machine can have the runtime on PATH and the SDK only per user.
$onPath = Get-Command dotnet -ErrorAction SilentlyContinue
$perUser = Join-Path $env:USERPROFILE ".dotnet\dotnet.exe"
if ($onPath -and (Test-DotnetSdk $onPath.Source)) { }
elseif (Test-DotnetSdk $perUser) { $env:PATH = (Split-Path $perUser) + ";$env:PATH" }
else { throw "No .NET SDK found. See README.md, Building." }

if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) {
  $tools = Join-Path $env:USERPROFILE ".dotnet\tools"
  if (Test-Path (Join-Path $tools "vpk.exe")) { $env:PATH = "$env:PATH;$tools" }
  else { throw "Velopack is not installed. Run: dotnet tool install --global vpk" }
}

Write-Host "Publishing Ricochet $Version for $Runtime, self-contained..." -ForegroundColor Cyan
if (Test-Path $publish) { Remove-Item -Recurse -Force $publish }
dotnet publish $project `
  --configuration Release `
  --runtime $Runtime `
  --self-contained true `
  -p:Platform=$platform `
  -p:WindowsAppSDKSelfContained=true `
  -p:Version=$Version `
  --output $publish `
  --nologo

foreach ($needed in "Ricochet.exe", "Ricochet.pri", "Assets\Fonts\Archivo.ttf", "Assets\ricochet.ico", "Assets\tray.ico") {
  if (-not (Test-Path (Join-Path $publish $needed))) {
    throw "The publish is missing $needed. An installer built from it would not run properly."
  }
}

if (-not $NoSmokeTest -and $Runtime -eq "win-x64") {
  Write-Host "Checking the published app starts..." -ForegroundColor Cyan
  $probe = Start-Process -FilePath (Join-Path $publish "Ricochet.exe") -ArgumentList "--tray" -PassThru -WorkingDirectory $publish
  Start-Sleep -Seconds 10
  if ($probe.HasExited) { throw "The published app exited immediately." }
  Stop-Process -Id $probe.Id -Force
}

Write-Host "Packing the installer..." -ForegroundColor Cyan
# The output folder is kept: CI puts the previous release there so Velopack
# can build a delta update against it.
vpk pack `
  --packId Ricochet `
  --packTitle "Ricochet Download Manager" `
  --packAuthors "LuciRift" `
  --packVersion $Version `
  --packDir $publish `
  --mainExe Ricochet.exe `
  --icon (Join-Path $project "Assets\ricochet.ico") `
  --outputDir $output `
  --runtime $Runtime `
  --shortcuts "StartMenuRoot,Desktop"

$setup = Get-ChildItem $output -Filter "*Setup.exe" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $setup) { throw "pack produced no Setup.exe" }
Write-Host ""
Write-Host ("Setup.exe is at {0} ({1:N0} MB)" -f $setup.FullName, ($setup.Length / 1MB)) -ForegroundColor Green
Write-Host "It is not code signed, so SmartScreen will warn on machines that have not seen it." -ForegroundColor Yellow
