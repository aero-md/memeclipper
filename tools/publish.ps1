# Produit publish\MemeClip-win-x64.zip : à dézipper n'importe où, rien d'autre à installer.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'publish\MemeClip'
$zip = Join-Path $root 'publish\MemeClip-win-x64.zip'
if (-not (Test-Path "$root\native\win-x64\libmpv-2.dll")) { & "$PSScriptRoot\fetch-libmpv.ps1" }
if (-not (Test-Path "$root\native\win-x64\gifski.exe")) { & "$PSScriptRoot\fetch-gifski.ps1" }
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish "$root\src\MemeClip.App" -c Release --self-contained -p:PublishSingleFile=true `
    -p:PublishReadyToRun=true -p:DebugType=none -o $out -v q
if ($LASTEXITCODE) { throw "dotnet publish a échoué ($LASTEXITCODE)." }
Remove-Item "$out\*.pdb"
Rename-Item "$out\MemeClip.App.exe" 'MemeClip.exe'
Compress-Archive $out $zip -Force
'{0} ({1:0} Mo)' -f $zip, ((Get-Item $zip).Length / 1MB)