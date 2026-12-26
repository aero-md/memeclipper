# Produit publish\MemeClipper-win-x64.zip : à dézipper n'importe où, rien d'autre à installer.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$out = Join-Path $root 'publish\MemeClipper'
$zip = Join-Path $root 'publish\MemeClipper-win-x64.zip'
if (-not (Test-Path "$root\native\win-x64\libmpv-2.dll")) { & "$PSScriptRoot\fetch-libmpv.ps1" }
if (-not (Test-Path "$root\native\win-x64\gifski.exe")) { & "$PSScriptRoot\fetch-gifski.ps1" }
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish "$root\src\MemeClipper.App" -c Release --self-contained -p:PublishSingleFile=true `
    -p:PublishReadyToRun=true -p:DebugType=none -o $out -v q
if ($LASTEXITCODE) { throw "dotnet publish a échoué ($LASTEXITCODE)." }
Remove-Item "$out\*.pdb"
Rename-Item "$out\MemeClipper.App.exe" 'MemeClipper.exe'
# Licences : textes du dépôt, plus ceux des paquets réellement utilisés.
Copy-Item "$root\LICENSE" $out
Copy-Item "$root\licenses" $out -Recurse
Move-Item "$out\gifski-LICENSE.txt" "$out\licenses"
$assets = Get-Content "$root\src\MemeClipper.App\obj\project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$nuget = @($assets.packageFolders.Keys)[0]
$runtime = dotnet msbuild "$root\src\MemeClipper.App" -getProperty:BundledNETCoreAppPackageVersion
function Copy-License($package, $file, $name) {
    $version = if ($package -eq 'microsoft.netcore.app.runtime.win-x64') { $runtime }
               else { (@($assets.libraries.Keys) -like "$package/*")[0].Split('/')[1] }
    Copy-Item (Join-Path $nuget "$package\$version\$file") "$out\licenses\$name"
}
Copy-License 'microsoft.netcore.app.runtime.win-x64' 'LICENSE.TXT' 'dotnet-LICENSE.txt'
Copy-License 'microsoft.netcore.app.runtime.win-x64' 'THIRD-PARTY-NOTICES.TXT' 'dotnet-NOTICES.txt'
Copy-License 'avalonia.angle.windows.natives' 'LICENSE' 'ANGLE.txt'
Copy-License 'skiasharp' 'LICENSE.txt' 'SkiaSharp.txt'
Copy-License 'skiasharp.nativeassets.win32' 'THIRD-PARTY-NOTICES.txt' 'SkiaSharp-NOTICES.txt'
Copy-License 'harfbuzzsharp.nativeassets.win32' 'THIRD-PARTY-NOTICES.txt' 'HarfBuzzSharp-NOTICES.txt'
Copy-License 'communitytoolkit.mvvm' 'License.md' 'CommunityToolkit.txt'
Copy-License 'communitytoolkit.mvvm' 'ThirdPartyNotices.txt' 'CommunityToolkit-NOTICES.txt'

Compress-Archive $out $zip -Force
'{0} ({1:0} Mo)' -f $zip, ((Get-Item $zip).Length / 1MB)