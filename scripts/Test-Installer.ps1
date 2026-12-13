param([Parameter(Mandatory = $true)][string]$Installer)
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'Run this install/uninstall smoke test only on a disposable GitHub Actions Windows runner.' }
$Installer = (Resolve-Path $Installer).Path
$installPath = Join-Path ([IO.Path]::GetTempPath()) ('Slate install smoke ' + [guid]::NewGuid().ToString('N'))
$boards = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Slate Boards'
$settings = Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Slate'
New-Item -ItemType Directory -Force -Path $boards, $settings | Out-Null
$probeName = 'installer-smoke-' + [guid]::NewGuid().ToString('N')
$boardProbe = Join-Path $boards "$probeName.slate"
$settingsProbe = Join-Path $settings "$probeName.txt"
Set-Content $boardProbe 'Preserve this saved board'
Set-Content $settingsProbe 'Preserve these settings'
$menu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Slate Whiteboard'
$desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Slate Whiteboard.lnk'
$registry = 'HKCU:/Software/Microsoft/Windows/CurrentVersion/Uninstall/adie47-uk.SlateWhiteboard'
try {
    $setup = Start-Process -FilePath $Installer -ArgumentList "/S /D=$installPath" -Wait -PassThru
    if ($setup.ExitCode -ne 0) { throw "Silent install failed: $($setup.ExitCode)" }
    foreach ($file in @((Join-Path $installPath 'Slate.exe'), (Join-Path $installPath 'Uninstall.exe'), (Join-Path $menu 'Slate Whiteboard.lnk'), $desktop)) {
        if (-not (Test-Path -LiteralPath $file)) { throw "Install did not create $file" }
    }
    if (-not (Test-Path $registry)) { throw 'The Windows Installed apps entry is missing.' }
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut((Join-Path $menu 'Slate Whiteboard.lnk'))
    if ($shortcut.TargetPath -ne (Join-Path $installPath 'Slate.exe')) { throw 'The Start menu shortcut points to the wrong executable.' }
    $uninstall = Start-Process -FilePath (Join-Path $installPath 'Uninstall.exe') -ArgumentList '/S' -Wait -PassThru
    if ($uninstall.ExitCode -ne 0) { throw "Silent uninstall failed: $($uninstall.ExitCode)" }
    $deadline = (Get-Date).AddSeconds(30)
    while ((Test-Path (Join-Path $installPath 'Slate.exe')) -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
    if ((Test-Path (Join-Path $installPath 'Slate.exe')) -or (Test-Path $registry) -or (Test-Path $desktop) -or (Test-Path (Join-Path $menu 'Slate Whiteboard.lnk'))) { throw 'Uninstall left application files, registration or shortcuts behind.' }
    if ((Get-Content $boardProbe) -ne 'Preserve this saved board' -or (Get-Content $settingsProbe) -ne 'Preserve these settings') { throw 'Uninstall changed saved boards or settings.' }
    Write-Output 'PASS install, Start menu/desktop shortcuts, Installed apps registration, uninstall and saved-data preservation'
} finally {
    Remove-Item -LiteralPath $boardProbe, $settingsProbe -Force -ErrorAction SilentlyContinue
}
