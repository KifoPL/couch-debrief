# Writes the winget manifests for a released version into tools/winget/manifests/k/KifoPL/CouchDebrief/<version>/,
# ready to open as a pull request on microsoft/winget-pkgs (or with `wingetcreate submit`). Run after the release is
# public, since winget's validation downloads the installer.
#   pwsh tools/winget/New-WingetManifest.ps1 -Version 0.2.0
param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$id = 'KifoPL.CouchDebrief'
$url = "https://github.com/KifoPL/couch-debrief/releases/download/v$Version/CouchDebrief-win-Setup.exe"
$tmp = Join-Path ([IO.Path]::GetTempPath()) "CouchDebrief-$Version-Setup.exe"
Invoke-WebRequest $url -OutFile $tmp
$sha = (Get-FileHash $tmp -Algorithm SHA256).Hash
Remove-Item $tmp
$dir = Join-Path $PSScriptRoot "manifests/k/KifoPL/CouchDebrief/$Version"
New-Item -ItemType Directory -Force $dir | Out-Null
$schema = '1.10.0'

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $schema
"@ | Set-Content -Encoding utf8 (Join-Path $dir "$id.yaml")

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
Platform:
- Windows.Desktop
MinimumOSVersion: 10.0.17763.0
InstallerType: exe
Scope: user
InstallModes:
- silent
InstallerSwitches:
  Silent: --silent
  SilentWithProgress: --silent
UpgradeBehavior: install
Installers:
- Architecture: x64
  InstallerUrl: $url
  InstallerSha256: $sha
ManifestType: installer
ManifestVersion: $schema
"@ | Set-Content -Encoding utf8 (Join-Path $dir "$id.installer.yaml")

@"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.$schema.schema.json
PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: en-US
Publisher: KifoPL
PublisherUrl: https://github.com/KifoPL
PublisherSupportUrl: https://github.com/KifoPL/couch-debrief/issues
PackageName: Couch Debrief
PackageUrl: https://couchdebrief.com
License: MIT
LicenseUrl: https://github.com/KifoPL/couch-debrief/blob/main/LICENSE
ShortDescription: An AI coach for your Rocket League replays. Sits in the tray and gives one thing to fix next game.
Moniker: couch-debrief
Tags:
- rocket-league
- replay
- coach
- gaming
ReleaseNotesUrl: https://github.com/KifoPL/couch-debrief/releases/tag/v$Version
ManifestType: defaultLocale
ManifestVersion: $schema
"@ | Set-Content -Encoding utf8 (Join-Path $dir "$id.locale.en-US.yaml")

Write-Host "Wrote $dir. Check with: winget validate --manifest $dir"
