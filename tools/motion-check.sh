#!/usr/bin/env bash
# ---------------------------------------------------------------------------
# motion-check.sh — "this commit only moved code" guard.
#
# Every god-class split in this project is committed under the same promise: the
# files change, the code inside them does not. That promise is what lets a split be
# reviewed in minutes instead of re-reading 3,000 lines - and it is exactly the
# promise a silently dropped method breaks (it happened once during the CardWindow
# split).
#
#   tools/motion-check.sh              HEAD~1 vs HEAD
#   tools/motion-check.sh <a> <b>      any two revisions
#   tools/motion-check.sh --staged     HEAD vs the index (pre-commit hook)
#
# Exit code 0 = method multiset identical, growth within the new-header allowance;
# 1 = drift (see the printed diff); 2 = bad usage / missing git / compile failure.
# ---------------------------------------------------------------------------
set -u

# Native drive path for csc: this bash has no "pwd -W", and the in-box csc turns a
# leading /e/... into "E:\e\..." and then fails to write its Win32 resource temp file.
ROOT=$(cd "$(dirname "$0")/.." && { cygpath -w . 2>/dev/null | tr -d '\r' || pwd; })
cd "$ROOT" || exit 2

CSC="C:/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
[ -x "$CSC" ] || CSC="/c/Windows/Microsoft.NET/Framework64/v4.0.30319/csc.exe"
EXE="$ROOT/tools/motion.exe"

if [ ! -f "$ROOT/tools/motion.exe" ] || [ "$ROOT/tools/motion.cs" -nt "$ROOT/tools/motion.exe" ]; then
  # Backslash, drive-relative paths: csc reads "tools/motion.cs" as a rooted option
  # when the shell's cwd is a POSIX path, and fails with CS1504.
  ( cd "$ROOT" && "$CSC" -nologo -codepage:65001 -out:'tools\motion.exe' 'tools\motion.cs' ) || {
    echo "motion.cs did not compile"; exit 2; }
fi

if ! command -v git >/dev/null 2>&1; then
  echo "git not found"; exit 2
fi

if [ "${1:-}" = "--staged" ]; then
  A=HEAD
  B="HEAD:index"          # sentinel: the tool reads the index instead of a revision
elif [ $# -eq 0 ]; then
  A=HEAD~1
  B=HEAD
elif [ $# -eq 2 ]; then
  A=$1
  B=$2
else
  echo "usage: motion-check.sh [<a> <b> | --staged]"; exit 2
fi

# New files pay for their own header (comment, usings, namespace, class, braces);
# real code growth is what this guard exists to catch.
if [ "$B" = "HEAD:index" ]; then
  ADDED=$(git diff --cached --name-status --diff-filter=A -- src | wc -l | tr -d ' ')
else
  ADDED=$(git diff --name-status --diff-filter=A "$A" "$B" -- src | wc -l | tr -d ' ')
fi
# Per new file a split pays for its header (banner comment, usings, namespace, class,
# closing braces) - measured at ~25-30 lines in this codebase - plus a little slack for
# the added usings in the file that stayed. Real code growth is what this must catch.
ALLOW=$((30 * ADDED + 15))

echo "motion-check: $A -> $B  (new src files: $ADDED, allowance +$ALLOW lines)"
if [ "$B" = "HEAD:index" ]; then
  # git stash-free index comparison: write the index into the object store as a tree
  # and hand that tree's hash to the tool.
  TREE=$(git write-tree) || { echo "cannot write index tree"; exit 2; }
  "$EXE" "$ROOT" "$A" "$TREE" "$ALLOW"
else
  "$EXE" "$ROOT" "$A" "$B" "$ALLOW"
fi
