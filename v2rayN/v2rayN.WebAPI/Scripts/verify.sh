#!/usr/bin/env bash
set -euo pipefail

on_error() {
  status=$?
  trap - ERR
  printf 'WebAPI verification failed at line %s: %s (exit %s)\n' "$1" "$2" "$status" >&2
  exit "$status"
}
trap 'on_error "$LINENO" "$BASH_COMMAND"' ERR

web_root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/.." && pwd)"
upstream_root="$(dirname -- "$web_root")"
output_dir="${1:-$web_root/publish/verify-linux-x64}"

dotnet="${DOTNET:-}"
if [[ "$dotnet" != */* && -n "$dotnet" ]]; then
  dotnet="$(command -v "$dotnet" || true)"
fi
if [[ -z "$dotnet" ]]; then
  if [[ -x "$web_root/.NET/dotnet" ]]; then
    dotnet="$web_root/.NET/dotnet"
  else
    dotnet="$(command -v dotnet || true)"
  fi
fi
if [[ -z "$dotnet" || ! -x "$dotnet" ]]; then
  printf 'Required build tool is not available: dotnet (expected .NET/dotnet or PATH)\n' >&2
  exit 1
fi
export NUGET_PACKAGES="${NUGET_PACKAGES:-$web_root/.packages/nuget}"

"$dotnet" restore "$web_root/v2rayN.WebAPI.csproj"
"$dotnet" restore "$web_root/Tests/v2rayN.WebAPI.Tests.csproj"
"$dotnet" restore "$upstream_root/ServiceLib.Tests/ServiceLib.Tests.csproj"
"$dotnet" build "$web_root/v2rayN.WebAPI.csproj" --configuration Release --no-restore
"$dotnet" test --project "$web_root/Tests/v2rayN.WebAPI.Tests.csproj" --configuration Release --no-restore
"$dotnet" test --project "$upstream_root/ServiceLib.Tests/ServiceLib.Tests.csproj" --configuration Release --no-restore
bash "$web_root/Scripts/publish-native.sh" linux-x64 "$output_dir"
test -x "$output_dir/v2rayN.WebAPI"
test -x "$output_dir/bin/xray/xray"
test -x "$output_dir/bin/sing_box/sing-box"
test -x "$output_dir/bin/mihomo/mihomo"
"$output_dir/bin/xray/xray" -version >/dev/null
"$output_dir/bin/sing_box/sing-box" version >/dev/null
"$output_dir/bin/mihomo/mihomo" -v >/dev/null
bash "$web_root/Tests/Integration/test-startup-security.sh" "$output_dir/v2rayN.WebAPI"
bash "$web_root/Tests/Integration/test-backup-restore-preflight.sh" "$output_dir/v2rayN.WebAPI"
bash "$web_root/Tests/Integration/test-core-bundle-cache.sh"
bash "$web_root/Tests/Integration/test-release-packaging.sh"
smoke_dir="$(mktemp -d "${TMPDIR:-/tmp}/v2rayn-api-package-smoke.XXXXXX")"
trap 'rm -rf "$smoke_dir"' EXIT HUP INT TERM
python3 "$web_root/Scripts/web-release-assets.py" package \
  --rid linux-x64 \
  --publish "$output_dir" \
  --dist "$smoke_dir/dist"
bash "$web_root/Tests/Integration/test-full-zip-runtime.sh" \
  "$smoke_dir/dist/v2rayN-linux-64-WebAPI.zip"
bash "$web_root/Tests/Integration/test-native-update-regression.sh" "$output_dir"
printf 'WebAPI verification passed; native publish ready: %s\n' "$output_dir/v2rayN.WebAPI"
