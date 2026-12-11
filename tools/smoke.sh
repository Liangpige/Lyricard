#!/bin/bash
# Compile and run the smoke tests against bin/Lyricard.exe (or $1).
# Uses the in-box csc, same as build.sh; no NuGet, no test framework.
set -u
cd "$(dirname "$0")/.." || exit 1

CSC="C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
[ -x "$CSC" ] || CSC="/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"

if [ ! -f bin/Lyricard.exe ]; then
  echo "bin/Lyricard.exe is missing - run: bash build.sh"
  exit 1
fi

# Keep every scratch file inside the repo: the workspace runs processes with a low-integrity
# token, and %TEMP% is not always writable for them (nine tests failed that way once).
export LYRICARD_SMOKE_TMP="$(pwd)/bin/smoke-tmp"
mkdir -p "$LYRICARD_SMOKE_TMP"

# ZipArchive lives in System.IO.Compression (the updater tests build a small release zip).
"$CSC" -nologo -r:System.IO.Compression.dll -r:System.IO.Compression.FileSystem.dll "-out:tools\\smoke.exe" "tools\\smoke.cs" || { echo "smoke.cs did not compile"; exit 1; }
exec ./tools/smoke.exe "$@"
