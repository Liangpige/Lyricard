#!/bin/bash
# ---------------------------------------------------------------------------
# tools/release.sh - one command for a full release.
#
# The 2026-12-11 post-mortem: three releases in a row failed because every step
# was hand-typed (version, README, notes, build, tag, push, upload) and nothing
# checked the *upgrade path* before the assets went public. This script does the
# steps in a fixed order and stops on the first broken precondition.
#
#   bash tools/release.sh              build, test, tag, push, create the release
#   bash tools/release.sh --dry-run    the same checks + build + tests, stop before git push
#   bash tools/release.sh --no-push    local only: build + tests + tag, no push/release
#   bash tools/release.sh --wait       after creating the release, wait for CI to finish
#   bash tools/release.sh --verify-only  build + verify + tests only (no tag/notes/README checks)
#
# Preconditions (all enforced):
#   - clean working tree, on main, gh logged in
#   - VERSION="x.y.z" in build.sh, tag vX.Y.Z unused locally and on origin
#   - docs/release-notes-vX.Y.Z.md exists and README already mentions vX.Y.Z
#   - the built zip has exactly the six expected entries (no data/, no sig.txt)
#   - SOURCE.txt was generated from a clean tree at HEAD
#   - smoke tests pass
# ---------------------------------------------------------------------------
set -u
cd "$(dirname "$0")/.." || exit 1

DRY=0
NOPUSH=0
WAIT=0
VERIFY=0
REPO_SLUG="Liangpige/Lyricard"
for a in "$@"; do
    case "$a" in
        --dry-run) DRY=1 ;;
        --no-push) NOPUSH=1 ;;
        --wait) WAIT=1 ;;
        --verify-only) VERIFY=1 ;;
        -h|--help) sed -n '2,26p' "$0"; exit 0 ;;
        *) echo "unknown flag: $a" >&2; exit 2 ;;
    esac
done

say() { printf '%s\n' "$*"; }
step() { printf '\n== %s ==\n' "$*"; }
die() { printf 'ERROR: %s\n' "$*" >&2; exit 1; }

# ---- 1. preflight -------------------------------------------------------
step "preflight"
VER=$(sed -n 's/^VERSION="\([0-9][0-9]*\.[0-9][0-9]*\.[0-9][0-9]*\)"$/\1/p' build.sh | head -1)
[ -n "$VER" ] || die 'build.sh has no VERSION="x.y.z" line'
TAG="v$VER"
say "version: $VER   tag: $TAG"

[ -z "$(git status --porcelain)" ] || die "working tree is dirty - commit or stash first:
$(git status --short | head -10)"
[ "$(git rev-parse --abbrev-ref HEAD)" = "main" ] || die "not on main ($(git rev-parse --abbrev-ref HEAD))"
if [ "$VERIFY" = 0 ]; then
    [ -z "$(git rev-parse -q --verify "refs/tags/$TAG")" ] || die "tag $TAG already exists locally"
    [ -z "$(git ls-remote --tags origin "refs/tags/$TAG")" ] || die "tag $TAG already exists on origin"
    [ -s "docs/release-notes-$TAG.md" ] || die "missing or empty docs/release-notes-$TAG.md"
    grep -q "v$VER" README.md || die "README does not mention v$VER yet"
fi
if [ "$NOPUSH" = 0 ] && [ "$DRY" = 0 ] && [ "$VERIFY" = 0 ]; then
    gh auth status >/dev/null 2>&1 || die "gh is not logged in"
fi
say "preflight ok"

# ---- 2. build -----------------------------------------------------------
step "build (bash build.sh dist)"
bash build.sh dist || die "build failed"

ZIP="dist/Lyricard-$TAG.zip"
EXE="dist/Lyricard-$TAG.exe"
SUMS="dist/sha256sums.txt"
[ -f "$ZIP" ] || die "missing $ZIP"
[ -f "$EXE" ] || die "missing $EXE"
[ -f "$SUMS" ] || die "missing $SUMS"

# ---- 3. verify the artifacts -------------------------------------------
step "verify artifacts"
EXPECTED=$'INSTALL.md\nLICENSE\nLyricard.exe\nMake shortcut.cmd\nREADME.md\nSOURCE.txt'
export ZIPW=$(cygpath -w "$(pwd)/$ZIP")
export EXEW=$(cygpath -w "$(pwd)/$EXE")
# Paths travel through the environment: inlining a Windows path into -Command
# loses its quotes through MSYS and PowerShell then parses it as an expression.
GOT=$(powershell.exe -NoProfile -Command \
    "Add-Type -AssemblyName System.IO.Compression.FileSystem; [IO.Compression.ZipFile]::OpenRead(\$env:ZIPW).Entries | ForEach-Object { \$_.FullName }" \
    | tr -d '\r' | sort)
[ "$GOT" = "$(printf '%s\n' "$EXPECTED" | sort)" ] || die "zip has unexpected entries:
$GOT"

if grep -qi 'data/' SOURCE.txt; then die "SOURCE.txt lists data/ (user data leaked into the zip?)"; fi
# "signed: no code signature; ..." is the expected line - fail only if the
# manifest still points at a detached signature file.
if grep -qi 'sig\.txt' SOURCE.txt; then die "SOURCE.txt still mentions sig.txt"; fi

HEAD8=$(git rev-parse --short HEAD)
grep -q "^commit: $HEAD8\$" SOURCE.txt || die "SOURCE.txt commit is not $HEAD8 (dirty tree?)"
say "zip contents: 6 files; SOURCE.txt commits $HEAD8"

ZIPSHA=$(powershell.exe -NoProfile -Command "(Get-FileHash -Algorithm SHA256 -LiteralPath \$env:ZIPW).Hash.ToLower()" | tr -d '\r')
EXESHA=$(powershell.exe -NoProfile -Command "(Get-FileHash -Algorithm SHA256 -LiteralPath \$env:EXEW).Hash.ToLower()" | tr -d '\r')
ZIPSZ=$(stat -c %s "$ZIP")
EXESZ=$(stat -c %s "$EXE")

# ---- 4. tests -----------------------------------------------------------
step "tests (smoke)"
bash tools/smoke.sh || die "smoke tests failed"

# ---- 5. summary before anything leaves the machine ----------------------
step "release candidate"
say "version : $VER"
say "commit  : $(git rev-parse HEAD)"
say "zip     : $(basename "$ZIP")  $ZIPSZ B  sha256:$ZIPSHA"
say "exe     : $(basename "$EXE")  $EXESZ B  sha256:$EXESHA"
say "notes   : docs/release-notes-$TAG.md ($(wc -l < "docs/release-notes-$TAG.md") lines)"

if [ "$DRY" = 1 ] || [ "$NOPUSH" = 1 ] || [ "$VERIFY" = 1 ]; then
    step "stop"
    say "stopped before tag/push (dry-run=$DRY no-push=$NOPUSH verify-only=$VERIFY)"
    exit 0
fi

# ---- 6. tag + push ------------------------------------------------------
step "tag + push"
git tag -a "$TAG" -m "$TAG" || die "git tag failed"
git push origin main || die "push main failed"
git push origin "$TAG" || die "push tag failed"

# ---- 7. release ---------------------------------------------------------
step "gh release create $TAG"
gh release create "$TAG" "$ZIP" "$EXE" "$SUMS" \
    --title "Lyricard $TAG" --notes-file "docs/release-notes-$TAG.md" \
    || die "gh release create failed"

# ---- 8. optionally wait for CI -----------------------------------------
if [ "$WAIT" = 1 ]; then
    step "wait for CI"
    HEAD=$(git rev-parse HEAD)
    for i in $(seq 1 60); do
        OUT=$(gh run list --branch main --limit 1 \
            --json headSha,status,conclusion,databaseId 2>/dev/null)
        if printf '%s' "$OUT" | grep -q "\"headSha\":\"$HEAD\""; then
            if printf '%s' "$OUT" | grep -q '"conclusion":"success"'; then
                RUN=$(printf '%s' "$OUT" | sed -n 's/.*"databaseId":\([0-9]*\).*/\1/p')
                say "CI run $RUN: success"
                WAIT_OK=1
                break
            fi
            if printf '%s' "$OUT" | grep -q '"conclusion":"failure"'; then
                die "CI failed - see: gh run view --log-failed"
            fi
        fi
        sleep 10
    done
    [ "${WAIT_OK:-0}" = 1 ] || say "CI still running; check with: gh run list --limit 1"
fi

step "done"
say "https://github.com/$REPO_SLUG/releases/tag/$TAG"
say ""
say "checklist:"
say "  [ ] desktop zip replaced ($(basename "$ZIP"))"
say "  [ ] AGENTS.md notes the release (hash, digest, CI run)"
say "  [ ] installed copy updated if this machine is the release tester"
