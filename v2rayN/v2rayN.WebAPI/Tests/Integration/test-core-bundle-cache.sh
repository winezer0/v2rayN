#!/usr/bin/env bash
set -euo pipefail

web_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../.." && pwd)"
fetch_script="$web_root/Scripts/fetch-core-bundle.sh"
for tool in python3; do
  command -v "$tool" >/dev/null 2>&1 || { printf 'Required test tool is missing: %s\n' "$tool" >&2; exit 1; }
done

temporary="$(mktemp -d "${TMPDIR:-/tmp}/v2rayn-core-cache-test.XXXXXX")"
trap 'rm -rf "$temporary"' EXIT HUP INT TERM
mock_bin="$temporary/mock-bin"
mkdir -p "$mock_bin"

python3 - "$temporary/fixture.zip" <<'PY'
import stat
import sys
import zipfile

bundle = "v2rayN-linux-64"
files = {
    "xray/xray": (b"fixture xray\n", 0o755),
    "sing_box/sing-box": (b"fixture sing-box\n", 0o755),
    "sing_box/libcronet.so": (b"fixture cronet\n", 0o644),
    "mihomo/mihomo": (b"fixture mihomo\n", 0o755),
    "Country.mmdb": (b"fixture\n", 0o644),
    "geoip-only-cn-private.dat": (b"fixture\n", 0o644),
    "geoip.dat": (b"fixture\n", 0o644),
    "geoip.metadb": (b"fixture\n", 0o644),
    "geosite.dat": (b"fixture\n", 0o644),
    "srss/geoip-cn.srs": (b"fixture\n", 0o644),
    "srss/geosite-cn.srs": (b"fixture\n", 0o644),
    "srss/geosite-category-ads-all.srs": (b"fixture\n", 0o644),
}
with zipfile.ZipFile(sys.argv[1], "w", compression=zipfile.ZIP_DEFLATED) as archive:
    for name, (content, mode) in files.items():
        entry = zipfile.ZipInfo(f"{bundle}/bin/{name}")
        entry.external_attr = (stat.S_IFREG | mode) << 16
        archive.writestr(entry, content)
PY

cat >"$mock_bin/curl" <<'SH'
#!/bin/sh
set -eu
output=""
while [ "$#" -gt 0 ]; do
  case "$1" in
    --output) output="$2"; shift 2 ;;
    *) shift ;;
  esac
done
test -n "$output"
count=0
if [ -f "$CORE_BUNDLE_TEST_DOWNLOAD_COUNT" ]; then
  count="$(cat "$CORE_BUNDLE_TEST_DOWNLOAD_COUNT")"
fi
printf '%s\n' "$((count + 1))" >"$CORE_BUNDLE_TEST_DOWNLOAD_COUNT"
cp "$CORE_BUNDLE_TEST_FIXTURE" "$output"
SH
chmod 755 "$mock_bin/curl"

export PATH="$mock_bin:$PATH"
export CORE_BUNDLE_TEST_FIXTURE="$temporary/fixture.zip"
export CORE_BUNDLE_TEST_DOWNLOAD_COUNT="$temporary/download-count"
export V2RAYN_CORE_BUNDLE_CACHE_DIR="$temporary/cache"

sh "$fetch_script" linux-x64 "$temporary/first/bin"
test "$(cat "$CORE_BUNDLE_TEST_DOWNLOAD_COUNT")" = 1
test -x "$temporary/first/bin/xray/xray"
grep -Fq '"rid":"linux-x64"' "$temporary/first/bin/.v2rayn-core-bundle.json"

sh "$fetch_script" linux-x64 "$temporary/second/bin"
test "$(cat "$CORE_BUNDLE_TEST_DOWNLOAD_COUNT")" = 1
test -x "$temporary/second/bin/sing_box/sing-box"

sh "$fetch_script" linux-x64 "$temporary/first/bin"
test "$(cat "$CORE_BUNDLE_TEST_DOWNLOAD_COUNT")" = 1

printf '{"rid":"linux-arm64","bundle":"v2rayN-linux-arm64"}\n' \
  >"$temporary/first/bin/.v2rayn-core-bundle.json"
sh "$fetch_script" linux-x64 "$temporary/first/bin"
test "$(cat "$CORE_BUNDLE_TEST_DOWNLOAD_COUNT")" = 1
grep -Fq '"rid":"linux-x64"' "$temporary/first/bin/.v2rayn-core-bundle.json"

mkdir -p "$temporary/legacy/bin"
cp -a "$temporary/first/bin/." "$temporary/legacy/bin/"
rm "$temporary/legacy/bin/.v2rayn-core-bundle.json"
sh "$fetch_script" linux-x64 "$temporary/legacy/bin"
test "$(cat "$CORE_BUNDLE_TEST_DOWNLOAD_COUNT")" = 1
grep -Fq '"rid":"linux-x64"' "$temporary/legacy/bin/.v2rayn-core-bundle.json"

printf 'corrupt archive' >"$temporary/cache/linux-x64/v2rayN-linux-64.zip"
sh "$fetch_script" linux-x64 "$temporary/third/bin"
test "$(cat "$CORE_BUNDLE_TEST_DOWNLOAD_COUNT")" = 2

V2RAYN_REFRESH_CORE_BUNDLE=true sh "$fetch_script" linux-x64 "$temporary/first/bin"
test "$(cat "$CORE_BUNDLE_TEST_DOWNLOAD_COUNT")" = 3

printf 'Core bundle cache smoke passed (RID marker checked; cache reused/repaired; explicit refresh fetched once).\n'
