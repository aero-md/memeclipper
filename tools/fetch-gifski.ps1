# Récupère gifski.exe et sa licence (hors dépôt) dans native\win-x64. Nécessite 7-Zip.
$ErrorActionPreference = 'Stop'
$url = 'https://github.com/ImageOptim/gifski/releases/download/1.34.0/gifski-1.34.0.tar.xz'
$sha = 'B9B6591AA163123D737353D9C8581EFDF3234D28EEAA45329B31DA905CD5A996'
$dest = Join-Path $PSScriptRoot '..\native\win-x64'
$tmp = Join-Path ([IO.Path]::GetTempPath()) "gifski-$([guid]::NewGuid().ToString('N'))"
$7z = "$env:ProgramFiles\7-Zip\7z.exe"
New-Item -ItemType Directory -Force $dest, $tmp | Out-Null
Invoke-WebRequest $url -OutFile "$tmp\gifski.tar.xz"
if ((Get-FileHash "$tmp\gifski.tar.xz" -Algorithm SHA256).Hash -ne $sha) { throw 'Empreinte SHA-256 inattendue.' }
& $7z e "$tmp\gifski.tar.xz" "-o$tmp" -y | Out-Null
if ($LASTEXITCODE) { throw "7-Zip a échoué ($LASTEXITCODE)." }
& $7z e "$tmp\gifski.tar" "-o$tmp" win\gifski.exe LICENSE -y | Out-Null
if ($LASTEXITCODE) { throw "7-Zip a échoué ($LASTEXITCODE)." }
Copy-Item "$tmp\gifski.exe" $dest
Copy-Item "$tmp\LICENSE" "$dest\gifski-LICENSE.txt"