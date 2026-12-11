#!/usr/bin/env bash
# ---------------------------------------------------------------------------
# install-hooks.sh — point this clone at tools/hooks (core.hooksPath).
#
# Reversible: "git config --unset core.hooksPath" puts git back on .git/hooks.
# Worth running once per clone; CI does not need it (CI checks out a squashed
# history, so the per-commit guard has nothing to compare).
# ---------------------------------------------------------------------------
set -u
ROOT=$(git rev-parse --show-toplevel 2>/dev/null) || { echo "not a git repo"; exit 1; }
cd "$ROOT" || exit 1
git config core.hooksPath tools/hooks && echo "core.hooksPath -> tools/hooks"
chmod +x tools/hooks/pre-commit 2>/dev/null || true
echo "pre-commit will run tools/motion-check.sh on commits that look like splits"
