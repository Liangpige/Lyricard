#!/usr/bin/env bash
# ---------------------------------------------------------------------------
# install-hooks.sh — hook this clone up to the motion guard.
#
# Why a wrapper in .git/hooks instead of "git config core.hooksPath tools/hooks":
# on this Windows/MSYS setup git refused to exec a hook that lives under tools/
# ("env: failed to run command 'tools/hooks/pre-commit': Permission denied") even
# with the exec bit set. A one-line shell wrapper in the standard location works,
# and the real logic stays versioned in tools/hooks/pre-commit.
#
# Reversible: delete .git/hooks/pre-commit.
# ---------------------------------------------------------------------------
set -u
ROOT=$(git rev-parse --show-toplevel 2>/dev/null) || { echo "not a git repo"; exit 1; }
cd "$ROOT" || exit 1

if git config --get core.hooksPath >/dev/null 2>&1; then
  git config --unset core.hooksPath
  echo "core.hooksPath cleared (it broke hook execution on this setup)"
fi

printf '#!/bin/sh\nexec bash "$(git rev-parse --show-toplevel)/tools/hooks/pre-commit"\n' > .git/hooks/pre-commit
chmod +x .git/hooks/pre-commit
chmod +x tools/hooks/pre-commit 2>/dev/null || true
echo "installed .git/hooks/pre-commit -> tools/hooks/pre-commit"
echo "it runs tools/motion-check.sh on commits that look like splits (MOTION_SKIP=1 skips once)"
