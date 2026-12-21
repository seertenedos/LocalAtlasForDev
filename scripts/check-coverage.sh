#!/usr/bin/env bash
# Fails when line coverage in a Cobertura report is below a threshold.
# Usage: scripts/check-coverage.sh <coverage.cobertura.xml> <min-percent>
set -euo pipefail
report="$1"; min="$2"
[ -f "$report" ] || { echo "No single coverage report at: $report"; exit 1; }
rate=$(grep -o -m1 'line-rate="[0-9.]*"' "$report" | head -1 | grep -o '[0-9.]*')
pct=$(awk -v r="$rate" 'BEGIN { printf "%.1f", r * 100 }')
echo "Core line coverage: ${pct}% (minimum ${min}%)"
awk -v p="$pct" -v m="$min" 'BEGIN { exit (p + 0 >= m + 0) ? 0 : 1 }' \
  || { echo "Coverage gate failed"; exit 1; }
