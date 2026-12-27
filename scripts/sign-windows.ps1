# Sign only FlowMerge build outputs. Never change the Windows trust stores.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('FlowCore.exe','FlowMerge.exe','FlowMerge-Setup-x64.msi')][string]$Artifact,
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{40}$')][string]$CertificateThumbprint,
    [string]$SignTool='signtool.exe',
    [switch]$AllowSelfSigned
)
$ErrorActionPreference='Stop'
$file=Join-Path (Split-Path $PSScriptRoot -Parent) "dist\$Artifact"
$tool=(Get-Command -Name $SignTool -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$sdk=Get-AuthenticodeSignature -LiteralPath $tool
if ($sdk.Status -ne 'Valid' -or $sdk.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation,') {
    throw 'Use SignTool from the Microsoft Windows SDK.'
}
$cert=Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
if (!$cert.HasPrivateKey -or $cert.NotAfter -lt (Get-Date) -or $cert.NotBefore -gt (Get-Date) -or
    $cert.EnhancedKeyUsageList.ObjectId -notcontains '1.3.6.1.5.5.7.3.3') {
    throw 'A current code signing certificate with a private key is required.'
}
$local=$cert.Subject -eq $cert.Issuer
if ($local -and !$AllowSelfSigned) {throw 'A self-signed certificate requires -AllowSelfSigned. It does not provide Windows publisher trust.'}
if (!$local -and !$cert.Verify()) {throw 'The signing certificate chain is not trusted.'}
& $tool sign /q /fd SHA256 /sha1 $CertificateThumbprint /tr http://timestamp.digicert.com /td SHA256 /d FlowMerge $file
if ($LASTEXITCODE) {throw "SignTool failed for $Artifact"}
$signed=Get-AuthenticodeSignature -LiteralPath $file
if ($signed.SignerCertificate.Thumbprint -ne $CertificateThumbprint -or !$signed.TimeStamperCertificate -or
    !$signed.TimeStamperCertificate.Verify() -or $signed.Status -eq 'HashMismatch' -or
    (!$local -and $signed.Status -ne 'Valid')) {throw "Unexpected Authenticode result for $Artifact"}
if ($local) {Write-Warning "Self-signed $Artifact. Verify against the published fingerprint. Windows may warn."}
