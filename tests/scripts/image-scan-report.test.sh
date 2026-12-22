#!/usr/bin/env bash
# Tests scripts/image-scan-report.sh with small made-up scans. Run it from anywhere; it needs only bash and jq.
set -euo pipefail
script="$(cd "$(dirname "$0")/../.." && pwd)/scripts/image-scan-report.sh"
dir=$(mktemp -d); trap 'rm -rf "$dir"' EXIT
failed=0

# scan <file> <ubuntu findings> <tools findings>; a finding is package:id:fixed-version, with nothing after : for no fix.
scan() {
  jq -n --arg os "$2" --arg tools "$3" '
    def list: split(" ") | map(select(. != "") | split(":")
      | { PkgName: .[0], VulnerabilityID: .[1], Severity: "MEDIUM", InstalledVersion: "1", FixedVersion: .[2] });
    { Results: [
      { Target: "image (ubuntu 26.04)", Class: "os-pkgs", Packages: [{ Name: "libc6" }], Vulnerabilities: ($os | list) },
      { Target: "opt/mongodb-tools/bin/mongodump", Class: "lang-pkgs", Vulnerabilities: ($tools | list) } ] }' > "$dir/$1"
}
report() { "$script" "$dir/latest" "$dir/edge" "$1" "$2"; }
ok() { echo "ok: $1"; }
bad() { echo "FAILED: $1"; failed=1; }
has() { if grep -qF -- "$2" <<<"$out"; then ok "$1"; else bad "$1"; echo "$out"; fi; }
hasnt() { if grep -qF -- "$2" <<<"$out"; then bad "$1"; echo "$out"; else ok "$1"; fi; }

scan latest "libc6:CVE-1:" "stdlib:CVE-2:1.27.5"; cp "$dir/latest" "$dir/edge"
out=$(report 100.20.1 100.20.1)
[ -z "$out" ] && ok "silent while nothing has a usable fix" || { bad "silent while nothing has a usable fix"; echo "$out"; }
out=$(report 100.20.1 100.9.0); hasnt "an older tools version is not news" "is out"

out=$(report 100.20.1 100.21.0)
has "a newer tools version is reported" "MONGODB_TOOLS_VERSION=100.21.0"
has "with the number of findings in the tools" "tools: 1."

scan edge "libc6:CVE-1:1.1" "stdlib:CVE-2:1.27.5"
out=$(report 100.20.1 100.20.1)
has "a published Ubuntu fix is reported" "| libc6 | CVE-1 | MEDIUM | 1 | 1.1 |"
hasnt "a finding in both images needs no release" "Publish a new version"
hasnt "a Go fix inside the tools is not reported" "CVE-2"

scan edge "" "stdlib:CVE-2:1.27.5"
out=$(report 100.20.1 100.20.1)
has "a fix on main only asks for a release" "Publish a new version"
has "and names it" "CVE-1"
hasnt "but not what main still has" "CVE-2"

scan edge "" ""
out=$(report 100.20.1 100.20.1); has "a clean edge image still compares with latest" "CVE-2"

echo '{"Results":[]}' > "$dir/edge"
if report 100.20.1 100.20.1 >/dev/null 2>&1; then bad "an empty scan is an error"; else ok "an empty scan is an error"; fi
scan edge "" ""
if report 100.20.1 null >/dev/null 2>&1; then bad "a missing tools version is an error"; else ok "a missing tools version is an error"; fi
exit $failed
