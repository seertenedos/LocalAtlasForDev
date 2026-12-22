#!/usr/bin/env bash
# Turns Trivy scans of the published images into a list of things someone can act on now, as Markdown.
# Prints nothing when there is nothing to do: findings without a published fix are left out on purpose.
# Usage: scripts/image-scan-report.sh <latest.json> <edge.json> <tools-version-in-Dockerfile> <newest-tools-version>
#   latest.json, edge.json: `trivy image --format json --list-all-pkgs` of the :latest and :edge images
set -euo pipefail
latest="$1"; edge="$2"; tools="$3"; newest="$4"
version='^[0-9]+\.[0-9]+\.[0-9]+$'
[[ "$tools" =~ $version && "$newest" =~ $version ]] || { echo "Bad MongoDB tools version: '$tools', '$newest'" >&2; exit 1; }

# One line per finding: package, id, severity, installed, fixed in, and whether it is inside the MongoDB tools.
findings() {
  # A scan that saw no Ubuntu packages did not work, and must not read as "all clear".
  jq -e '[.Results[]? | select(.Class == "os-pkgs") | .Packages[]?] | length > 0' "$1" >/dev/null \
    || { echo "No Ubuntu packages in $1: the scan is not usable" >&2; return 1; }
  jq -r '.Results[] | (.Target | test("^/?opt/mongodb-tools/")) as $tools | .Vulnerabilities[]?
    | [.PkgName, .VulnerabilityID, .Severity, .InstalledVersion, (.FixedVersion // "" | if . == "" then "-" else . end),
       (if $tools then "tools" else "image" end)] | @tsv' "$1" | sort -u
}
table() {
  echo; echo "| Package | Finding | Severity | Installed | Fixed in |"; echo "|---|---|---|---|---|"
  awk -F'\t' '{ printf "| %s | %s | %s | %s | %s |\n", $1, $2, $3, $4, $5 }'; echo
}
edge_findings=$(findings "$edge")
latest_findings=$(findings "$latest")

# A fix exists for something outside the MongoDB tools. (Findings inside them name the Go version that has the fix,
# which only MongoDB can build with, so those wait for a new tools version below.)
fixable=$(awk -F'\t' '$6 == "image" && $5 != "-"' <<<"$edge_findings")
if [ -n "$fixable" ]; then
  echo "### Fixes are out for packages in the image"
  echo
  echo "Merge the open Dependabot pull request for the base images or app packages. If there is none, the fixed base"
  echo "image may not be published yet. Once it is, its digest in the Dockerfile can also be raised by hand."
  table <<<"$fixable"
fi

if [ "$newest" != "$tools" ] && [ "$(printf '%s\n' "$tools" "$newest" | sort -V | tail -1)" = "$newest" ]; then
  echo "### MongoDB Database Tools $newest is out"
  echo
  echo "The image has $tools. Set \`MONGODB_TOOLS_VERSION=$newest\` in the Dockerfile. Known findings in the current"
  echo "tools: $(awk -F'\t' '$6 == "tools" { print $2 }' <<<"$edge_findings" | sort -u | grep -c . || true)."
  echo
fi

# In :latest but no longer in :edge, so main already has the fix and people on :latest do not.
released=$(awk -F'\t' 'NR == FNR { seen[$1 FS $2 FS $6]; next } NF && !(($1 FS $2 FS $6) in seen)' \
  <(echo "$edge_findings") <(echo "$latest_findings"))
if [ -n "$released" ]; then
  echo "### Fixed on main, not in a release yet"
  echo
  echo "Publish a new version to get these fixes to people who use \`:latest\`."
  table <<<"$released"
fi
