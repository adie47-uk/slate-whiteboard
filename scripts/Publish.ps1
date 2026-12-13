param(
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [string]$CertificateThumbprint,
    [string]$SignToolPath = 'signtool.exe',
    [switch]$BuildInstaller,
    [string]$MakensisPath
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
[xml]$project = Get-Content (Join-Path $root 'src/Slate.App/Slate.App.csproj')
$version = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
$destination = Join-Path $root "artifacts/$version/$Runtime"
dotnet publish (Join-Path $root 'src/Slate.App/Slate.App.csproj') -c Release -r $Runtime --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishReadyToRun=false -p:DebugType=None -p:DebugSymbols=false -o $destination
if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
if ($CertificateThumbprint) { & (Join-Path $PSScriptRoot 'Sign-Release.ps1') -ExePath (Join-Path $destination 'Slate.exe') -CertificateThumbprint $CertificateThumbprint -SignToolPath $SignToolPath }
Copy-Item (Join-Path $root 'README.md') (Join-Path $destination 'README.md')
Copy-Item (Join-Path $root 'START HERE.txt') (Join-Path $destination 'START HERE.txt')
Copy-Item (Join-Path $root 'SIGNING.md') (Join-Path $destination 'SIGNING.md')
Copy-Item (Join-Path $root 'VALIDATION.md') (Join-Path $destination 'VALIDATION.md')
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $destination 'LICENSE')
Copy-Item (Join-Path $root 'docs') $destination -Recurse -Force
Copy-Item (Join-Path $root 'licenses') $destination -Recurse -Force
Get-ChildItem $destination -Filter '*.pdb' | Remove-Item
$zip = Join-Path $root "artifacts/Slate-$version-$Runtime.zip"
Compress-Archive -Path "$destination/*" -DestinationPath $zip -Force
Write-Output "Built $zip"
if ($BuildInstaller) {
    & (Join-Path $PSScriptRoot 'Build-Installer.ps1') -Runtime $Runtime -PublishDirectory $destination -MakensisPath $MakensisPath
    if ($CertificateThumbprint) {
        & (Join-Path $PSScriptRoot 'Sign-Release.ps1') -ExePath (Join-Path $root "artifacts/Slate-$version-$Runtime-setup.exe") -CertificateThumbprint $CertificateThumbprint -SignToolPath $SignToolPath
    }
}
