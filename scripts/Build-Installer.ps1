param(
    [ValidateSet('win-x64', 'win-arm64')][string]$Runtime = 'win-x64',
    [Parameter(Mandatory = $true)][string]$PublishDirectory,
    [string]$OutputDirectory,
    [string]$MakensisPath
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
[xml]$project = Get-Content (Join-Path $root 'src/Slate.App/Slate.App.csproj')
$version = $project.SelectSingleNode('/Project/PropertyGroup/Version').InnerText
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'artifacts' }
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$OutputDirectory = (Resolve-Path $OutputDirectory).Path
$published = (Resolve-Path $PublishDirectory).Path
if (-not (Test-Path (Join-Path $published 'Slate.exe'))) { throw 'Publish the Windows app before building the installer.' }
if (-not $MakensisPath) {
    $compiler = Get-Command makensis.exe -ErrorAction SilentlyContinue
    if (-not $compiler) { $compiler = Get-Command makensis -ErrorAction SilentlyContinue }
    if ($compiler) { $MakensisPath = $compiler.Source }
    elseif (${env:ProgramFiles(x86)} -and (Test-Path "${env:ProgramFiles(x86)}/NSIS/makensis.exe")) { $MakensisPath = "${env:ProgramFiles(x86)}/NSIS/makensis.exe" }
    else { throw 'Install NSIS 3.08+ or pass -MakensisPath to its compiler.' }
}
$generated = Join-Path $OutputDirectory ".installer/$Runtime"
New-Item -ItemType Directory -Force -Path $generated | Out-Null
$manifest = Join-Path $generated 'uninstall-files.nsh'
$lines = [System.Collections.Generic.List[string]]::new()
foreach ($file in Get-ChildItem -LiteralPath $published -File -Recurse) {
    $relative = [IO.Path]::GetRelativePath($published, $file.FullName).Replace('/', '\')
    if ($relative.Contains('$') -or $relative.Contains('"')) { throw 'Unsupported character in a published filename.' }
    $lines.Add('Delete "$INSTDIR\' + $relative + '"')
}
foreach ($directory in Get-ChildItem -LiteralPath $published -Directory -Recurse | Sort-Object { $_.FullName.Length } -Descending) {
    $relative = [IO.Path]::GetRelativePath($published, $directory.FullName).Replace('/', '\')
    if ($relative.Contains('$') -or $relative.Contains('"')) { throw 'Unsupported character in a published directory name.' }
    $lines.Add('RMDir "$INSTDIR\' + $relative + '"')
}
[IO.File]::WriteAllLines($manifest, $lines, [Text.UTF8Encoding]::new($false))
$output = Join-Path $OutputDirectory "Slate-$version-$Runtime-setup.exe"
$arguments = @("-DVERSION=$version", "-DARCH=$Runtime", "-DPUBLISH_DIR=$published", "-DOUTPUT_FILE=$output", "-DAPP_ROOT=$root", "-DUNINSTALL_FILES=$manifest", (Join-Path $root 'installer/Slate.nsi'))
& $MakensisPath @arguments
if ($LASTEXITCODE -ne 0) { throw 'NSIS installer compilation failed.' }
Write-Output "Built $output"
