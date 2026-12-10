# Signs a release zip for the Lyricard updater (S2 in docs/release-signing.md).
#
# Output (next to the zip, in -OutDir):
#   sig.txt          base64 RSA-2048 / SHA-256 signature over "version\nsha256"
#   sha256sums.txt   "<sha256>  <zip name>", for people who download by hand
#
# Run this AFTER build.sh dist and AFTER the zip is final; upload both files to the release.
# ASCII only: run with powershell.exe -NoProfile -ExecutionPolicy Bypass -File.

param(
    [Parameter(Mandatory = $true)][string]$Zip,
    [Parameter(Mandatory = $true)][string]$Version,
    [string]$Pfx = (Join-Path $env:USERPROFILE "lyricard-signing\lyricard-signing.pfx"),
    [string]$PasswordFile = (Join-Path $env:USERPROFILE "lyricard-signing\password.txt"),
    [string]$OutDir = "dist"
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path $Zip)) { throw "zip not found: $Zip" }
if (-not (Test-Path $Pfx)) { throw "pfx not found: $Pfx" }
if (-not (Test-Path $PasswordFile)) { throw "password file not found: $PasswordFile" }
if ($Version -notmatch '^v?\d+\.\d+\.\d+$') { throw "version must look like 0.5.10 or v0.5.10, got '$Version'" }
# The updater signs/verifies "v" + major.minor.build regardless of tag spelling.
$payloadVersion = "v" + $Version.TrimStart("v")
if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }

$sha = (Get-FileHash -Path $Zip -Algorithm SHA256).Hash.ToLowerInvariant()
$password = (Get-Content -Path $PasswordFile -Raw).Trim()
$secure = ConvertTo-SecureString -String $password -AsPlainText -Force
$cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($Pfx, $secure)

$payload = $payloadVersion + "`n" + $sha
$bytes = [System.Text.Encoding]::UTF8.GetBytes($payload)
# Extension methods are not callable as instance methods from PowerShell 5.1.
$rsa = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
$sig = $rsa.SignData($bytes, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
    [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
$sigB64 = [Convert]::ToBase64String($sig)

$sigPath = Join-Path $OutDir "sig.txt"
Set-Content -Path $sigPath -Value $sigB64 -Encoding ASCII
Set-Content -Path (Join-Path $OutDir "sha256sums.txt") `
    -Value ($sha + "  " + [System.IO.Path]::GetFileName($Zip)) -Encoding ASCII

# Self-check with the certificate's own public half, so a broken PFX never produces a bad release.
$pub = $rsa
$ok = $pub.VerifyData($bytes, $sig, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
    [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
if (-not $ok) { throw "self-check failed: signature does not verify" }

Write-Output ("signed " + [System.IO.Path]::GetFileName($Zip))
Write-Output ("version=" + $payloadVersion)
Write-Output ("sha256=" + $sha)
Write-Output ("sig=" + $sigPath + " (" + $sigB64.Length + " chars)")
