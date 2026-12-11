#!/usr/bin/env bash
# Release download tracker.
#
# GitHub only reports a lifetime download count per asset, so "how many people
# updated" cannot be read off that number: one person who follows every release
# adds one download per version. This script snapshots the counters and reports
# the delta since the previous snapshot, plus a downloads/hour rate, so each
# release gets a measured first-day figure instead of a guessed one.
#
# Usage (run it right after publishing, and again a few hours later):
#   bash tools/usage.sh            record a snapshot and print the deltas
#   bash tools/usage.sh --dry-run  print deltas without recording
#
# Snapshots live in tools/.usage/snapshots.tsv (git-ignored, local only).
set -u
REPO="${REPO:-Liangpige/Lyricard}"
DIR="$(cd "$(dirname "$0")" && pwd)/.usage"
SNAP="$DIR/snapshots.tsv"
DRY=0
[ "${1:-}" = "--dry-run" ] && DRY=1

mkdir -p "$DIR"
NOW_S=$(date -u +%s)
NOW_TS=$(date -u -d "@$NOW_S" +%Y-%m-%dT%H:%M:%SZ)

# gawk cannot open paths that contain non-ASCII characters under MSYS, so the
# snapshot is read through a plain temp copy instead of its real location.
SNAPREAD=$(mktemp)
[ -s "$SNAP" ] && cp "$SNAP" "$SNAPREAD"

TMP=$(mktemp)
if ! gh api "repos/$REPO/releases" --paginate \
      --jq '.[] | .tag_name as $t | .published_at as $p | .assets[] | select(.name|test("\\.(zip|exe)$")) | [$t,$p,.name,(.download_count|tostring)] | @tsv' > "$TMP"; then
  echo "usage: gh api failed (not logged in?)" >&2
  exit 1
fi

# Previous snapshot: take the newest timestamp group that exists.
PREV_TS=""
PREV_S=0
if [ -s "$SNAP" ]; then
  PREV_TS=$(cut -f1 "$SNAP" | tail -1)
  PREV_S=$(date -u -d "$PREV_TS" +%s)
fi

awk -F'\t' -v now="$NOW_S" -v nowts="$NOW_TS" -v prevts="$PREV_TS" -v snap="$SNAPREAD" -v prevs="$PREV_S" -v dry="$DRY" '
  function epoch(s,   c,y,m,d,H,M,S,t) {
    # 2026-12-11T09:41:28Z
    y=substr(s,1,4)+0; m=substr(s,6,2)+0; d=substr(s,9,2)+0
    H=substr(s,12,2)+0; M=substr(s,15,2)+0; S=substr(s,18,2)+0
    return mktime(y" "m" "d" "H" "M" "S) - 0
  }
  # current counts, aggregated per tag
  {
    tag=$1; pub=$3+0 ? "" : ""; published[$1]=$2
    key=$1 SUBSEP $3
    cur[key]=$4
    tags[$1]=1
  }
  END {
    # previous per-tag totals (only from the last snapshot group)
    while ((getline line < snap) > 0) {
      split(line, f, "\t")
      if (f[1] != prevts) continue
      old[f[2]] += f[4]
      seen[f[2]] = 1
    }
    printf "%-10s %-20s %7s %7s %7s %7s %8s %8s\n", "tag", "published", "total", "prev", "delta", "gap(h)", "d/h", "avg/h"
    n=0
    for (t in tags) order[++n]=t
    # newest first
    for (i=1;i<=n;i++) for (j=i+1;j<=n;j++) {
      a=published[order[i]]; b=published[order[j]]
      if (a < b) { x=order[i]; order[i]=order[j]; order[j]=x }
    }
    tot=0; totd=0
    for (i=1;i<=n;i++) {
      t=order[i]
      sum=0
      for (k in cur) { split(k, kk, SUBSEP); if (kk[1]==t) sum += cur[k] }
      oldsum = (t in old) ? old[t] : 0
      d = (prevts == "") ? 0 : sum - oldsum
      hrs = (now - epoch(published[t])) / 3600.0
      gap = (prevts == "") ? 0 : (now - prevs) / 3600.0
      drate = (gap > 0.05) ? d / gap : 0
      rate = (hrs > 0.1) ? sum / hrs : 0
      printf "%-10s %-20s %7d %7d %7d %7.1f %8.2f %8.2f\n", t, published[t], sum, oldsum, d, gap, drate, rate
      tot += sum; totd += d
    }
    printf "%-10s %-20s %7d %7s %7d\n", "TOTAL", "", tot, "", totd
    if (prevts == "") {
      printf "\nfirst snapshot recorded at %s - rerun in a few hours for a delta\n", nowts
    } else {
      printf "\nprevious snapshot: %s\n", prevts
    }
  }
' < "$TMP"

if [ "$DRY" = 0 ]; then
  awk -F'\t' -v nowts="$NOW_TS" '{ printf "%s\t%s\t%s\t%s\n", nowts, $1, $3, $4 }' < "$TMP" >> "$SNAP"
  echo "snapshot appended: $SNAP"
fi

rm -f "$TMP" "$SNAPREAD"
