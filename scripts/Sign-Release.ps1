param(
    [Parameter(Mandatory = $true)][string]$ExePath,
    [Parameter(Mandatory = $true)][ValidatePattern('^[A-Fa-f0-9]{40}$')][string]$CertificateThumbprint,
    [string]$SignToolPath = 'signtool.exe',
    [string]$TimestampUrl = 'https://timestamp.digicert.com'
)
$ErrorActionPreference = 'Stop'
if (-not $IsWindows -and $PSVersionTable.PSEdition -eq 'Core') { throw 'Run signing on Windows.' }
$file = (Resolve-Path -LiteralPath $ExePath).Path
$certificate = Get-Item -LiteralPath "Cert:/CurrentUser/My/$CertificateThumbprint"
if (-not $certificate.HasPrivateKey) { throw 'The signing identity has no accessible private key.' }
if ($certificate.NotAfter -lt (Get-Date) -or $certificate.NotBefore -gt (Get-Date)) { throw 'The certificate is not currently valid.' }
if (-not ($certificate.EnhancedKeyUsageList.ObjectId -contains '1.3.6.1.5.5.7.3.3')) { throw 'Use a certificate issued for code signing.' }
$chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
try {
    if (-not $chain.Build($certificate)) { throw 'The certificate does not chain to a trusted authority on this computer.' }
} finally { $chain.Dispose() }
& $SignToolPath sign /s My /sha1 $CertificateThumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $file
if ($LASTEXITCODE -ne 0) { throw 'Signing failed; do not distribute this build as signed.' }
& $SignToolPath verify /pa /v $file
if ($LASTEXITCODE -ne 0) { throw 'Signature verification failed.' }
Write-Output "Signed and verified $file"
