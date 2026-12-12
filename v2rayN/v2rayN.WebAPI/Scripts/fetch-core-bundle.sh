#!/bin/sh
set -eu

if [ "$#" -ne 2 ]; then
  echo "Usage: $0 <linux-x64|linux-arm64|linux-riscv64|linux-loongarch64> <destination-bin-directory>" >&2
  exit 2
fi

rid="$1"
destination="$2"

case "$rid" in
  linux-x64) bundle="v2rayN-linux-64" ;;
  linux-arm64) bundle="v2rayN-linux-arm64" ;;
  linux-riscv64) bundle="v2rayN-linux-riscv64" ;;
  linux-loongarch64) bundle="v2rayN-linux-loong64" ;;
  *)
    echo "Unsupported runtime identifier: $rid" >&2
    exit 2
    ;;
esac

cache_enabled="${V2RAYN_CORE_BUNDLE_CACHE:-true}"
refresh="${V2RAYN_REFRESH_CORE_BUNDLE:-false}"
case "$cache_enabled" in true|false) ;; *) echo "V2RAYN_CORE_BUNDLE_CACHE must be true or false" >&2; exit 2 ;; esac
case "$refresh" in true|false) ;; *) echo "V2RAYN_REFRESH_CORE_BUNDLE must be true or false" >&2; exit 2 ;; esac

default_cache_home="${XDG_CACHE_HOME:-${HOME:-/tmp}/.cache}"
cache_root="${V2RAYN_CORE_BUNDLE_CACHE_DIR:-$default_cache_home/v2rayN/core-bundles}"
cache_dir="$cache_root/$rid"
cached_archive="$cache_dir/$bundle.zip"

is_complete_payload() {
  root="$1"
  for required_file in \
    xray/xray \
    sing_box/sing-box \
    mihomo/mihomo \
    Country.mmdb \
    geoip-only-cn-private.dat \
    geoip.dat \
    geoip.metadb \
    geosite.dat \
    srss/geoip-cn.srs \
    srss/geosite-cn.srs \
    srss/geosite-category-ads-all.srs; do
    if [ ! -s "$root/$required_file" ]; then
      return 1
    fi
  done

  if [ ! -x "$root/xray/xray" ] || [ ! -x "$root/sing_box/sing-box" ] || [ ! -x "$root/mihomo/mihomo" ]; then
    return 1
  fi

  if [ "$rid" = "linux-x64" ] || [ "$rid" = "linux-arm64" ]; then
    [ -s "$root/sing_box/libcronet.so" ] || return 1
  fi
}

is_complete_installed_bin() {
  root="$1"
  is_complete_payload "$root" || return 1
  marker="$root/.v2rayn-core-bundle.json"
  [ -s "$marker" ] \
    && grep -Fq "\"rid\":\"$rid\"" "$marker" \
    && grep -Fq "\"bundle\":\"$bundle\"" "$marker"
}

extract_bundle() {
  python3 - "$1" "$2" <<'PY'
import os
import pathlib
import stat
import sys
import zipfile

archive_path, destination = sys.argv[1:]
destination = pathlib.Path(destination).resolve()
try:
    with zipfile.ZipFile(archive_path) as archive:
        for member in archive.infolist():
            name = pathlib.PurePosixPath(member.filename)
            if name.is_absolute() or ".." in name.parts:
                raise ValueError(f"Unsafe archive path: {member.filename}")
            extracted = pathlib.Path(archive.extract(member, destination))
            permissions = stat.S_IMODE(member.external_attr >> 16)
            if permissions and extracted.is_file():
                os.chmod(extracted, permissions)
except (OSError, RuntimeError, ValueError, zipfile.BadZipFile) as error:
    print(f"Could not extract Core bundle: {error}", file=sys.stderr)
    raise SystemExit(1)
PY
}

if [ "$refresh" != "true" ] && is_complete_installed_bin "$destination"; then
  printf 'Complete %s Core/data bundle already exists at %s; skipping download\n' "$rid" "$destination"
  exit 0
fi

if ! command -v python3 >/dev/null 2>&1; then
  echo "Required Core bundle tool is not available: python3" >&2
  exit 1
fi

temporary_directory="$(mktemp -d "${TMPDIR:-/tmp}/v2rayn-core-bundle.XXXXXX")"
cache_temporary=""
cleanup() {
  rm -rf "$temporary_directory"
  if [ -n "$cache_temporary" ]; then
    rm -f "$cache_temporary"
  fi
}
trap cleanup EXIT
trap 'exit 129' HUP
trap 'exit 130' INT
trap 'exit 143' TERM
unpacked="$temporary_directory/unpacked"
mkdir -p "$unpacked"
source_bin=""
used_cache=false

if [ "$cache_enabled" = "true" ] && [ "$refresh" != "true" ] && [ -s "$cached_archive" ]; then
  if extract_bundle "$cached_archive" "$unpacked" 2>/dev/null \
    && is_complete_payload "$unpacked/$bundle/bin"; then
    source_bin="$unpacked/$bundle/bin"
    used_cache=true
    printf 'Using cached complete %s Core/data bundle: %s\n' "$rid" "$cached_archive"
  else
    printf 'Cached %s Core/data bundle is invalid; fetching a fresh bundle\n' "$rid" >&2
    rm -f "$cached_archive" 2>/dev/null || true
    rm -rf "$unpacked"
    mkdir -p "$unpacked"
  fi
fi

if [ "$used_cache" != "true" ]; then
  if ! command -v curl >/dev/null 2>&1; then
    echo "Required Core bundle tool is not available: curl" >&2
    exit 1
  fi

  bundle_url="https://raw.githubusercontent.com/2dust/v2rayN-core-bin/refs/heads/master/$bundle.zip"
  downloaded_archive="$temporary_directory/core-bundle.zip"
  printf 'Downloading complete %s Core/data bundle\n' "$rid"
  curl --fail --location --retry 3 --retry-delay 2 --silent --show-error \
    --output "$downloaded_archive" "$bundle_url"
  extract_bundle "$downloaded_archive" "$unpacked"
  source_bin="$unpacked/$bundle/bin"
  if ! is_complete_payload "$source_bin"; then
    echo "Downloaded Core bundle is incomplete for $rid" >&2
    exit 1
  fi

  if [ "$cache_enabled" = "true" ]; then
    mkdir -p "$cache_dir"
    cache_temporary="$cache_dir/.$bundle.zip.tmp.$$"
    cp "$downloaded_archive" "$cache_temporary"
    mv -f "$cache_temporary" "$cached_archive"
    cache_temporary=""
  fi
fi

if [ ! -d "$source_bin" ]; then
  echo "Core bundle payload is missing for $rid" >&2
  exit 1
fi

mkdir -p "$destination"
# Preserve the complete official bin/ tree, including future upstream assets and Cores.
cp -a "$source_bin/." "$destination/"
chmod 755 \
  "$destination/xray/xray" \
  "$destination/sing_box/sing-box" \
  "$destination/mihomo/mihomo"
if [ -f "$destination/sing_box/libcronet.so" ]; then
  chmod 644 "$destination/sing_box/libcronet.so"
fi
printf '{"rid":"%s","bundle":"%s"}\n' "$rid" "$bundle" \
  >"$destination/.v2rayn-core-bundle.json"

printf 'Integrated complete upstream %s Core/data bin payload into %s\n' "$rid" "$destination"
