# Host side of the clean-machine acceptance: stages the payload and drives Windows Sandbox.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\sandbox\run.ps1
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\sandbox\run.ps1 -Zip <path-to-zip>
#
# Windows Sandbox ships with Win10/11 Pro but is off by default. If it is missing this
# script prints the one elevated command that turns it on (a reboot is required).

param(
    [string]$Zip = '',
    [int]$TimeoutSec = 480,
    # Turn Windows Sandbox on when it is missing (needs an elevated shell, one reboot).
    [switch]$Enable
)

$ErrorActionPreference = 'Stop'
$proj = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)

if (-not $Zip) {
    $Zip = (Get-ChildItem (Join-Path $proj 'dist\released') -Filter 'Lyricard-v*.zip' -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending | Select-Object -First 1).FullName
}
if (-not $Zip -or -not (Test-Path $Zip)) { throw "no release zip found; pass -Zip <path>" }
$Zip = (Resolve-Path $Zip).Path

$stage = Join-Path $proj 'dist\sandbox'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

Copy-Item $Zip $stage -Force
Copy-Item (Join-Path $PSScriptRoot 'acceptance.ps1') $stage -Force

# Expected exe hash: take the exe out of the zip so the sandbox copy can prove it matches.
$zipName = Split-Path -Leaf $Zip
$tmp = Join-Path $env:TEMP 'lyricard-acceptance-exe'
if (Test-Path $tmp) { Remove-Item $tmp -Recurse -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$z = [System.IO.Compression.ZipFile]::OpenRead($Zip)
try {
    $entry = $z.Entries | Where-Object { $_.Name -eq 'Lyricard.exe' } | Select-Object -First 1
    if ($entry) {
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $tmp, $true)
        $hash = (Get-FileHash $tmp -Algorithm SHA256).Hash.ToLower()
        Set-Content -Path (Join-Path $stage 'expected.sha256') -Value $hash -Encoding ASCII
        Write-Host ("expected exe sha256: " + $hash)
    }
} finally { $z.Dispose() }
if (Test-Path $tmp) { Remove-Item $tmp -Force }

$result = Join-Path $stage 'result.txt'
if (Test-Path $result) { Remove-Item $result -Force }

$wsbExe = Join-Path $env:WINDIR 'System32\WindowsSandbox.exe'
if (-not (Test-Path $wsbExe)) {
    $admin = $false
    try { $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) } catch { }
    if ($Enable -and $admin) {
        Write-Host "Windows Sandbox is missing - enabling it now (this takes a minute)..."
        try {
            $r = Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All -NoRestart -ErrorAction Stop
            Write-Host ""
            Write-Host ("feature state: " + $r.RestartNeeded)
            Write-Host "Enabled. RESTART the PC, then double-click 验收.cmd again."
        } catch {
            Write-Host ("could not enable: " + $_.Exception.Message)
        }
        exit 0
    }
    Write-Host ""
    Write-Host "Windows Sandbox is not installed on this machine."
    Write-Host "Enable it once from an ELEVATED PowerShell, then reboot:"
    Write-Host ""
    Write-Host "  Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All"
    Write-Host ""
    Write-Host ("The payload is staged at " + $stage + " (zip, acceptance.ps1, expected.sha256).")
    exit 2
}

$xml = Get-Content (Join-Path $PSScriptRoot 'acceptance.wsb.in') -Raw
$escaped = [System.Security.SecurityElement]::Escape($stage)
$wsbPath = Join-Path $env:TEMP 'lyricard-acceptance.wsb'
# Write without a BOM: Windows Sandbox parses the .wsb as XML and a BOM in front of
# '<?xml' has been seen to make it fail silently on some builds.
[System.IO.File]::WriteAllText($wsbPath, $xml.Replace('__FOLDER__', $escaped), (New-Object System.Text.UTF8Encoding($false)))

Write-Host ("launching sandbox for " + $zipName + " ...")
Start-Process -FilePath $wsbExe -ArgumentList ('"' + $wsbPath + '"')

$deadline = (Get-Date).AddSeconds($TimeoutSec)
while ((Get-Date) -lt $deadline -and -not (Test-Path $result)) { Start-Sleep -Seconds 2 }

if (-not (Test-Path $result)) {
    Write-Host ("no result.txt after " + $TimeoutSec + " s - check the sandbox window")
    exit 3
}

Write-Host ""
Get-Content $result | ForEach-Object { Write-Host $_ }
$failed = (Get-Content $result | Where-Object { $_ -like 'FAIL*' }).Count
if ($failed -gt 0) { exit 1 }
