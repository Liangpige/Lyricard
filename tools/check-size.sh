#!/bin/bash
# Line-count guard. Fails when a source file is over the budget and not on the
# baseline, or when a baselined file grew beyond its recorded size.
# Baseline = files still waiting for their split; delete a line once it is done.
# Run from the repo root.
set -u
LIMIT=600
BASELINE=tools/size-baseline.txt
bad=0

base_of() {
  [ -f "$BASELINE" ] || return 0
  awk -v f="$1" '$2==f {print $1; exit}' "$BASELINE"
}

for f in src/*.cs; do
  n=$(wc -l < "$f")
  b=$(base_of "$f")
  if [ -n "$b" ]; then
    if [ "$n" -gt "$b" ]; then
      echo "GREW: $f ($n > baseline $b)"
      bad=1
    fi
  elif [ "$n" -gt "$LIMIT" ]; then
    echo "TOO BIG: $f ($n > $LIMIT)"
    bad=1
  fi
done

if [ "$bad" -ne 0 ]; then
  echo "check-size: FAIL"
  exit 1
fi
echo "check-size: OK (budget $LIMIT; $(wc -l < "$BASELINE" 2>/dev/null || echo 0) baselined)"
