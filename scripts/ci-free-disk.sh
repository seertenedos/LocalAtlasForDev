#!/usr/bin/env bash
# Frees space on a hosted CI runner, but only when it is short: deleting takes one to three minutes.
# mongot will not build indexes when the disk is about 85% full (see spike/README.md), and the images and
# builds still have to fit, so clean up well before that.
set -euo pipefail
limit=${1:-60}
used=$(df --output=pcent / | tail -1 | tr -dc '0-9')
df -h /
if [ "$used" -lt "$limit" ]; then
  echo "${used}% used, under ${limit}%: nothing to clean up"
  exit 0
fi
echo "${used}% used, ${limit}% or more: removing tools the jobs do not need"
sudo rm -rf /usr/share/dotnet /usr/local/lib/android /opt/ghc /opt/hostedtoolcache/CodeQL
df -h /
