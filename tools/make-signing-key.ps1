# Generates the Lyricard release-signing key (S2), outside the repo.
#
# Produces:
#   <OutDir>\lyricard-signing.pfx   RSA-2048 private key, password protected
#   <OutDir>\public.txt             modulus / exponent in base64, for src/UpdateKey.g.cs
#   <OutDir>\password.txt           the generated password (rotate it and keep both offline!)
#
# The certificate is removed from the user store after export, so the PFX is the only copy.
# ASCII only: this file must run under Windows PowerShell with -ExecutionPolicy Bypass.

param(
    [string]$OutDir = (Join-Path $env:USERPROFILE "lyricard-signing"),
    [string]$Password = "",
    [string]$Subject = "CN=Lyricard Release Signing"
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Security

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
$pfxPath = Join-Path $OutDir "lyricard-signing.pfx"
if (Test-Path $pfxPath) { throw "Refusing to overwrite $pfxPath" }

function New-Password([int]$len) {
    $chars = "abcdefghijkmnopqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789"
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    $buf = New-Object byte[] $len
    $rng.GetBytes($buf)
    $sb = New-Object System.Text.StringBuilder
    foreach ($b in $buf) { [void]$sb.Append($chars[$b % $chars.Length]) }
    return $sb.ToString()
}

if ([string]::IsNullOrEmpty($Password)) { $Password = New-Password 28 }

$cert = New-SelfSignedCertificate -Type Custom -Subject $Subject `
    -KeyUsage DigitalSignature -KeyExportPolicy Exportable `
    -KeyLength 2048 -KeyAlgorithm RSA -HashAlgorithm SHA256 `
    -NotAfter (Get-Date).AddYears(20) -CertStoreLocation "Cert:\CurrentUser\My"

$secure = ConvertTo-SecureString -String $Password -AsPlainText -Force
$pfx = $cert.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $Password)
[System.IO.File]::WriteAllBytes($pfxPath, $pfx)

$rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($cert)
$p = $rsa.ExportParameters($false)
$mod = [Convert]::ToBase64String($p.Modulus)
$exp = [Convert]::ToBase64String($p.Exponent)

# Short id for logs: first 8 bytes of SHA-256(modulus), hex.
$sha = [System.Security.Cryptography.SHA256]::Create()
$id = ([BitConverter]::ToString($sha.ComputeHash($p.Modulus)) -replace "-", "").Substring(0, 16).ToLowerInvariant()

Set-Content -Path (Join-Path $OutDir "public.txt") -Value ("modulus=" + $mod + "`nexponent=" + $exp + "`nkeyid=" + $id) -Encoding ASCII
Set-Content -Path (Join-Path $OutDir "password.txt") -Value $Password -Encoding ASCII

# Keep the key only in the PFX.
Remove-Item ("Cert:\CurrentUser\My\" + $cert.Thumbprint) -Force

Write-Output ("pfx=" + $pfxPath)
Write-Output ("keyid=" + $id)
Write-Output ("modulus=" + $mod)
Write-Output ("exponent=" + $exp)
