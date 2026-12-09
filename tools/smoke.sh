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

"$CSC" -nologo "-out:tools\smoke.exe" "tools\smoke.cs" || { echo "smoke.cs did not compile"; exit 1; }
exec ./tools/smoke.exe "$@"
