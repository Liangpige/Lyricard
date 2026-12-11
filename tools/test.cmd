@echo off
rem ---------------------------------------------------------------------------
rem test.cmd - one entry point for every test suite the app ships with.
rem
rem   1. cfg round-trip   (src\CardConfig.cs compiled with its harness)
rem   2. layout self-test (src\CardConfig.cs + src\LayoutEngine.cs + harness)
rem   3. smoke tests      (tools\smoke.cs, reflection over bin\Lyricard.exe)
rem   4. motion guard     (tools\motion-check.sh, same revision vs itself)
rem
rem Needs bin\Lyricard.exe: run "bash build.sh" first (CI builds before this).
rem Exit code 0 = every suite passed, 1 = something failed or is missing.
rem The .cs harnesses are compiled into %TEMP% so the tree stays clean.
rem ---------------------------------------------------------------------------
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set ROOT=%~dp0..
set FAIL=0

if not exist "%ROOT%\bin\Lyricard.exe" (
  echo bin\Lyricard.exe is missing - run: bash build.sh
  exit /b 1
)

echo.
echo == cfg round-trip
call "%~dp0run-cfgtest.cmd"
if errorlevel 1 set FAIL=1

echo.
echo == layout self-test
call "%~dp0run-layouttest.cmd"
if errorlevel 1 set FAIL=1

echo.
echo == smoke tests
"%CSC%" -nologo -codepage:65001 -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll -out:"%TEMP%\lyricard-smoke.exe" "%~dp0smoke.cs"
if errorlevel 1 (
  echo smoke.cs did not compile
  set FAIL=1
) else (
  "%TEMP%\lyricard-smoke.exe" "%ROOT%\bin\Lyricard.exe"
  if errorlevel 1 set FAIL=1
)

echo.
echo == motion guard self-check
rem Same revision on both sides: proves the guard compiles and runs under this
rem bash/git (the per-commit comparison itself happens in the pre-commit hook).
bash "%~dp0motion-check.sh" HEAD HEAD
if errorlevel 1 (
  echo motion-check.sh failed its self-check
  set FAIL=1
)

echo.
if "%FAIL%"=="0" (
  echo ALL TESTS PASSED
  exit /b 0
)
echo TESTS FAILED
exit /b 1
