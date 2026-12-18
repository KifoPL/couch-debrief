# Renders card.html to site/assets/share-card.png at 1280x640 with headless Edge.
$here = $PSScriptRoot
$out = Join-Path $here '..\..\..\site\assets\share-card.png' | Resolve-Path -ErrorAction SilentlyContinue
if (-not $out) { $out = [IO.Path]::GetFullPath((Join-Path $here '..\..\..\site\assets\share-card.png')) }
$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
$src = 'file:///' + ((Join-Path $here 'card.html') -replace '\\', '/')
& $edge --headless=new --disable-gpu --hide-scrollbars --force-device-scale-factor=1 `
  --window-size=1280,640 --screenshot="$out" $src | Out-Null
Write-Host "Wrote $out"
