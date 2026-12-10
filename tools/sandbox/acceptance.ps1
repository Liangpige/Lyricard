# Clean-machine acceptance, normally runs INSIDE Windows Sandbox (fresh Windows each launch).
# $Root must contain the release zip; everything else is created under $Root\run.
# Results are written to $Root\result.txt.
#
# Host-side smoke of this script itself: powershell -File acceptance.ps1 -Root <dir> -NoShutdown
# ASCII only: the sandbox console defaults to a codepage that mangles Chinese.

param(
    [string]$Root = 'C:\accept',
    [switch]$NoShutdown
)

$ErrorActionPreference = 'Continue'
$log = New-Object System.Collections.ArrayList
$fail = 0

function Chk($name, $ok, $detail) {
    if ($ok) { [void]$log.Add("PASS  $name  $detail") }
    else { [void]$log.Add("FAIL  $name  $detail"); $script:fail++ }
}

function Say($text) { [void]$log.Add($text) }

function Finish {
    Say ""
    if ($fail -eq 0) { Say 'RESULT: ALL PASS' } else { Say ("RESULT: " + $fail + " FAILED") }
    $out = Join-Path $Root 'result.txt'
    Set-Content -Path $out -Value ($log -join "`r`n") -Encoding UTF8
    $log | ForEach-Object { Write-Host $_ }
    if (-not $NoShutdown) {
        Start-Sleep -Seconds 3
        shutdown /s /t 0 /f | Out-Null
    }
    exit $script:fail
}

Say "Lyricard clean-machine acceptance"
Say ("root: " + $Root)
Say ("host: " + $env:COMPUTERNAME + "  user: " + $env:USERNAME)
Say ("os: " + (Get-CimInstance Win32_OperatingSystem).Caption + " " + (Get-CimInstance Win32_OperatingSystem).Version)
Say ("date: " + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss'))
Say ""

# --- 1. zip unpacks ---------------------------------------------------------
$zip = Get-ChildItem (Join-Path $Root '*.zip') -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -First 1
Chk 'zip present' ($null -ne $zip) $(if ($zip) { $zip.Name + ' ' + $zip.Length + ' B' } else { 'no zip in ' + $Root })
if (-not $zip) { Finish }

$dest = Join-Path $Root 'run'
# .NET delete rather than Remove-Item: no PSProvider overhead and no profile hooks.
if ([System.IO.Directory]::Exists($dest)) { try { [System.IO.Directory]::Delete($dest, $true) } catch { } }
Expand-Archive -LiteralPath $zip.FullName -DestinationPath $dest -Force -ErrorAction SilentlyContinue
$exe = Join-Path $dest 'Lyricard.exe'
Chk 'exe extracted' (Test-Path $exe) $exe
$names = @(Get-ChildItem $dest -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name)
Chk 'payload files' ($names.Count -ge 4) ($names -join ',')

# --- 2. payload matches the published hash ----------------------------------
$expectedFile = Join-Path $Root 'expected.sha256'
if (Test-Path $expectedFile) {
    $expected = (Get-Content $expectedFile -Raw).Trim().ToLower()
    $actual = ''
    if (Test-Path $exe) { $actual = (Get-FileHash $exe -Algorithm SHA256).Hash.ToLower() }
    Chk 'exe sha256' ($actual -eq $expected) ("expected " + $expected + " actual " + $actual)
} else {
    Say 'SKIP  exe sha256  (no expected.sha256 next to the zip)'
}

if (-not (Test-Path $exe)) { Finish }

# --- 3. first run: proccount probe ------------------------------------------
$p = Start-Process -FilePath $exe -ArgumentList '--proccount' -PassThru -Wait -ErrorAction SilentlyContinue
Chk 'proccount exit' ($p -and $p.ExitCode -eq 0) $(if ($p) { 'exit=' + $p.ExitCode } else { 'did not start' })
$pc = Join-Path $dest 'data\proccount.txt'
if (Test-Path $pc) {
    $txt = (Get-Content $pc -Raw).Trim()
    Chk 'proccount wrote data file' ($txt -match 'all=\d+') $txt.Replace("`r", ' ').Replace("`n", ' ')
} else {
    Chk 'proccount wrote data file' $false $pc
}

# --- 4. background run: no autostart key, log is created --------------------
$bg = Start-Process -FilePath $exe -ArgumentList '--background' -PassThru -ErrorAction SilentlyContinue
Start-Sleep -Seconds 12
$alive = $bg -and -not $bg.HasExited
Chk 'background stays alive' $alive $(if ($bg) { 'pid=' + $bg.Id } else { 'no pid' })

$cfg = Join-Path $dest 'data\config.ini'
$logf = Join-Path $dest 'data\amc.log'
Chk 'seeded config.ini' (Test-Path $cfg) $cfg
Chk 'wrote amc.log' (Test-Path $logf) $(if (Test-Path $logf) { (Get-Item $logf).Length.ToString() + ' B' } else { '' })
if (Test-Path $cfg) {
    $ci = Get-Content $cfg -Raw
    Chk 'default AutoStart off' ($ci -match 'AutoStart=False') 'AutoStart=False expected'
    Chk 'no NaN in config' (-not ($ci -match '=NaN')) 'Left/Top must not be persisted as NaN'
}
$run = (Get-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name Lyricard -ErrorAction SilentlyContinue).Lyricard
Chk 'no autostart registry entry' (-not $run) ("run=" + $run)

if ($bg -and -not $bg.HasExited) { Stop-Process -Id $bg.Id -Force -ErrorAction SilentlyContinue }
Start-Sleep -Seconds 2

# --- 5. uninstall keeps the user's own lyrics -------------------------------
$lrcDir = Join-Path $dest 'data\lrc'
New-Item -ItemType Directory -Force -Path $lrcDir | Out-Null
Set-Content -Path (Join-Path $lrcDir 'marker.lrc') -Value "[00:01.00]acceptance marker" -Encoding ASCII

$u = Start-Process -FilePath $exe -ArgumentList '--uninstall --silent' -PassThru -Wait -ErrorAction SilentlyContinue
Chk 'uninstall exit' ($u -and $u.ExitCode -eq 0) $(if ($u) { 'exit=' + $u.ExitCode } else { 'did not start' })
Start-Sleep -Seconds 10
Chk 'data folder removed' (-not (Test-Path (Join-Path $dest 'data'))) (Join-Path $dest 'data')

$backup = Get-ChildItem $dest -Directory -Filter 'Lyricard-Backup-*' -ErrorAction SilentlyContinue | Select-Object -First 1
Chk 'backup folder created' ($null -ne $backup) $(if ($backup) { $backup.Name } else { 'none' })
if ($backup) {
    Chk 'user lrc preserved' (Test-Path (Join-Path $backup.FullName 'lrc\marker.lrc')) (Join-Path $backup.FullName 'lrc\marker.lrc')
}
$exeGone = -not (Test-Path $exe)
$dirEmpty = ((Get-ChildItem $dest -Force -ErrorAction SilentlyContinue | Measure-Object).Count -eq 0)
Chk 'exe removed' ($exeGone -or $dirEmpty) ("exeGone=" + $exeGone + " dirEmpty=" + $dirEmpty)

Finish
