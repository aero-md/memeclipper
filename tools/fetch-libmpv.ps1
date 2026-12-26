# Récupère libmpv-2.dll (117 Mo, hors dépôt) dans native\win-x64. Nécessite 7-Zip.
$ErrorActionPreference = 'Stop'
# Copie du build shinchiro 20261210 : son dépôt ne garde que les 30 dernières releases.
$url = 'https://github.com/aero-md/memeclipper/releases/download/v1.0.0/mpv-dev-x86_64-20261210-git-afd386480c.7z'
$sha = '9F7CB0C52E4E1297AA5AB2E33FE59273B81646A8D93B9361042D8D4C875D3AF5'
$dest = Join-Path $PSScriptRoot '..\native\win-x64'
$tmp = Join-Path ([IO.Path]::GetTempPath()) "libmpv-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force $dest, $tmp | Out-Null
Invoke-WebRequest $url -OutFile "$tmp\mpv.7z"
if ((Get-FileHash "$tmp\mpv.7z" -Algorithm SHA256).Hash -ne $sha) { throw 'Empreinte SHA-256 inattendue.' }
& "$env:ProgramFiles\7-Zip\7z.exe" e "$tmp\mpv.7z" "-o$dest" libmpv-2.dll -y | Out-Null
if ($LASTEXITCODE) { throw "7-Zip a échoué ($LASTEXITCODE)." }