#!/usr/bin/env python3
"""Build or verify the v2rayN WebAPI `WebAPI-update.json` release manifest.

The manifest is published next to the v2rayN WebAPI Release assets. Every URL points at the
release tag in the repository that produced the assets.

Verification also opens each update archive and cross-checks its embedded API and WebUI build
identities against the manifest. Update archives carry the API executable, API identity, and the
bundled static WebUI; user data and Core files are neither packaged nor touched by self-update.

Usage:
  web-update-manifest.py write --version 7.25.4 --repository winezer0/v2rayN --commit <sha> \
      --build-date 2026-09-28T00:00:00Z --dist dist --output dist/WebAPI-update.json
  web-update-manifest.py verify --manifest dist/WebAPI-update.json --dist dist [--repository winezer0/v2rayN]
"""

from __future__ import annotations

import argparse
import hashlib
import json
import re
import sys
import zipfile
from pathlib import Path

PRODUCT = "v2rayN.WebAPI"
ASSET_MAP_PATH = Path(__file__).resolve().parent.parent / "Assets" / "web-assets.json"
BUILD_IDENTITY_NAME = "v2rayN.WebAPI.build.json"
WEB_UI_IDENTITY_NAME = "v2rayN-WebUI.build.json"
APP_EXECUTABLE_NAMES = {
    "linux-x64": "v2rayN.WebAPI",
    "linux-arm64": "v2rayN.WebAPI",
    "linux-riscv64": "v2rayN.WebAPI",
    "linux-loongarch64": "v2rayN.WebAPI",
    "win-x64": "v2rayN.WebAPI.exe",
    "win-arm64": "v2rayN.WebAPI.exe",
}
WINDOWS_PE_MACHINES = {
    "win-x64": 0x8664,
    "win-arm64": 0xAA64,
}
MAX_ARCHIVE_ENTRIES = 10000
MAX_EXPANDED_ARCHIVE_BYTES = 1024 * 1024 * 1024
VERSION_RE = re.compile(
    r"^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)"
    r"(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$"
)
REPOSITORY_RE = re.compile(r"^[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9_.-]+$")
OFFICIAL_URL_RE = re.compile(
    r"^https://github\.com/[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9_.-]+/releases/download/(?P<tag>[^/]+)/(?P<asset>[^/]+)$"
)


def fail(message: str) -> None:
    print(f"web-update manifest error: {message}", file=sys.stderr)
    raise SystemExit(1)


def load_assets() -> dict[str, dict[str, str]]:
    """Read the RID-to-asset map shared with the packager and the embedded runtime map."""
    try:
        data = json.loads(ASSET_MAP_PATH.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        fail(f"could not read {ASSET_MAP_PATH}: {exc}")
    if not isinstance(data, dict) or not isinstance(data.get("assets"), list):
        fail(f"{ASSET_MAP_PATH} is missing its assets list")
    assets: dict[str, dict[str, str]] = {}
    for entry in data["assets"]:
        if not isinstance(entry, dict):
            fail(f"{ASSET_MAP_PATH} contains a non-object asset entry")
        values = (entry.get("rid"), entry.get("arch"), entry.get("full"), entry.get("update"))
        if not all(isinstance(value, str) and value for value in values) or values[0] in assets:
            fail(f"{ASSET_MAP_PATH} contains an invalid or duplicate asset entry")
        assets[values[0]] = {"arch": values[1], "full": values[2], "update": values[3]}
    if not assets:
        fail(f"{ASSET_MAP_PATH} contains no assets")
    return assets


ASSETS = load_assets()


def full_asset_name(rid: str) -> str:
    return ASSETS[rid]["full"]


def app_asset_name(rid: str) -> str:
    return ASSETS[rid]["update"]


def asset_url(repository: str, version: str, asset: str) -> str:
    return f"https://github.com/{repository}/releases/download/{version}/{asset}"


def release_rids(excluded_rids: list[str] | None = None) -> list[str]:
    excluded = set(excluded_rids or [])
    unknown = excluded - ASSETS.keys()
    if unknown:
        fail(f"unknown excluded runtime identifier(s): {', '.join(sorted(unknown))}")
    selected = [rid for rid in ASSETS if rid not in excluded]
    if not selected:
        fail("the release manifest must include at least one runtime identifier")
    return selected


def require_release_files(dist: Path, rids: list[str]) -> None:
    for rid in rids:
        for asset in (full_asset_name(rid), app_asset_name(rid)):
            path = dist / asset
            if not path.is_file() or path.stat().st_size == 0:
                fail(f"release asset is missing or empty: {path}")


def normalize_member_path(archive_name: str, member_name: str) -> str:
    """Normalize an archive entry exactly like the Web runtime package stager does."""
    if not member_name or member_name.startswith("/") or "\\" in member_name or "\0" in member_name:
        fail(f"update archive {archive_name} contains an invalid archive path: {member_name!r}")
    segments = [segment for segment in member_name.split("/") if segment]
    if not segments or any(segment in (".", "..") or ":" in segment for segment in segments):
        fail(f"update archive {archive_name} contains an invalid archive path: {member_name!r}")
    return "/".join(segments)


def app_member_allowed(path: str, rid: str) -> bool:
    return path in (APP_EXECUTABLE_NAMES[rid], BUILD_IDENTITY_NAME) or path.startswith("wwwroot/")


def verify_windows_pe(stream, size: int, archive_name: str, expected_machine: int) -> None:
    if size < 64:
        fail(f"update archive {archive_name} does not contain a Windows PE executable")
    dos_header = stream.read(64)
    if len(dos_header) != 64 or dos_header[:2] != b"MZ":
        fail(f"update archive {archive_name} does not contain a Windows PE executable")
    pe_offset = int.from_bytes(dos_header[0x3C:0x40], "little")
    if pe_offset < 64 or pe_offset + 26 > size:
        fail(f"update archive {archive_name} has a truncated Windows PE header")
    stream.seek(pe_offset)
    pe_header = stream.read(26)
    if len(pe_header) != 26 or pe_header[:4] != b"PE\0\0":
        fail(f"update archive {archive_name} has a truncated Windows PE header")
    machine = int.from_bytes(pe_header[4:6], "little")
    sections = int.from_bytes(pe_header[6:8], "little")
    optional_size = int.from_bytes(pe_header[20:22], "little")
    characteristics = int.from_bytes(pe_header[22:24], "little")
    optional_start = pe_offset + 24
    if (machine != expected_machine or sections == 0 or characteristics & 0x0002 == 0
            or optional_size < 2 or optional_start + optional_size > size):
        fail(f"update archive {archive_name} executable is not a Windows PE32+ image for its declared runtime identifier")
    if int.from_bytes(pe_header[24:26], "little") != 0x20B:
        fail(f"update archive {archive_name} executable is not a Windows PE32+ image for its declared runtime identifier")


def web_ui_archive_hash(files: list[dict[str, object]]) -> str:
    files.sort(key=lambda item: item["path"])
    canonical = json.dumps(files, separators=(",", ":"), ensure_ascii=False).encode("utf-8")
    return hashlib.sha256(canonical).hexdigest()


def verify_app_archive_identity(
    archive: Path,
    rid: str,
    version: str,
    commit: str,
    build_date: str,
    expected_web_ui_sha256: str | None = None,
    require_web_ui: bool = False,
) -> str | None:
    """Validate archive contents, API identity, and (for new releases) the WebUI identity."""
    archive_name = archive.name
    executable_name = APP_EXECUTABLE_NAMES[rid]
    includes_web_ui = expected_web_ui_sha256 is not None or require_web_ui
    seen: set[str] = set()
    identity_bytes: bytes | None = None
    web_ui_identity_bytes: bytes | None = None
    executable_info: zipfile.ZipInfo | None = None
    web_ui_files: list[dict[str, object]] = []
    entry_count = 0
    expanded_bytes = 0
    try:
        handle = zipfile.ZipFile(archive)
    except (OSError, zipfile.BadZipFile) as exc:
        fail(f"update archive {archive_name} could not be read: {exc}")
    with handle:
        for info in handle.infolist():
            entry_count += 1
            if entry_count > MAX_ARCHIVE_ENTRIES:
                fail(f"update archive {archive_name} has more than {MAX_ARCHIVE_ENTRIES} entries")
            path = normalize_member_path(archive_name, info.filename)
            if path in seen:
                fail(f"update archive {archive_name} contains a duplicate archive path: {path}")
            seen.add(path)
            if not app_member_allowed(path, rid):
                fail(f"update archive {archive_name} contains an entry outside the WebAPI/WebUI update layout: {path}")
            if path.startswith("wwwroot/") and not includes_web_ui:
                fail(f"update archive {archive_name} includes WebUI files without a manifest WebUI identity")
            unix_type = (info.external_attr >> 16) & 0xF000
            if unix_type not in (0, 0x4000, 0x8000):
                fail(f"update archive {archive_name} contains a link or special entry: {path}")
            if unix_type == 0x4000 or info.filename.endswith("/"):
                fail(f"update archive {archive_name} contains an unexpected directory entry: {path}")
            if any(segment.casefold() in (".env", ".env.example") for segment in path.split("/")):
                fail(f"update archive {archive_name} contains an environment file: {path}")
            expanded_bytes += info.file_size
            if expanded_bytes > MAX_EXPANDED_ARCHIVE_BYTES:
                fail(f"update archive {archive_name} expands beyond the supported size")
            if path == BUILD_IDENTITY_NAME:
                identity_bytes = handle.read(info)
            elif path == executable_name:
                executable_info = info
            elif path == f"wwwroot/{WEB_UI_IDENTITY_NAME}":
                web_ui_identity_bytes = handle.read(info)
            elif path.startswith("wwwroot/"):
                digest = hashlib.sha256()
                with handle.open(info) as stream:
                    for chunk in iter(lambda: stream.read(1024 * 1024), b""):
                        digest.update(chunk)
                web_ui_files.append({
                    "path": path.removeprefix("wwwroot/"),
                    "sha256": digest.hexdigest(),
                    "size": info.file_size,
                })
        if rid in WINDOWS_PE_MACHINES and executable_info is not None:
            with handle.open(executable_info) as executable_stream:
                verify_windows_pe(executable_stream, executable_info.file_size, archive_name, WINDOWS_PE_MACHINES[rid])

    for required in (executable_name, BUILD_IDENTITY_NAME):
        if required not in seen:
            fail(f"update archive {archive_name} is missing {required}")
    if identity_bytes is None:
        fail(f"update archive {archive_name} has an unreadable {BUILD_IDENTITY_NAME}")
    if executable_info is None:
        fail(f"update archive {archive_name} has an unreadable {executable_name}")
    try:
        identity = json.loads(identity_bytes.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        fail(f"update archive {archive_name} has an invalid {BUILD_IDENTITY_NAME}: {exc}")
    if not isinstance(identity, dict):
        fail(f"update archive {archive_name} has an invalid {BUILD_IDENTITY_NAME}: expected a JSON object")

    expected = {"product": PRODUCT, "version": version, "commit": commit, "buildDate": build_date, "rid": rid}
    for field, value in expected.items():
        actual = identity.get(field)
        if actual != value:
            fail(
                f"update archive {archive_name} identity mismatch for {field}: "
                f"{actual!r} does not match the manifest value {value!r}"
            )

    if not includes_web_ui:
        return None
    required_web_ui_files = {"wwwroot/index.html", f"wwwroot/{WEB_UI_IDENTITY_NAME}"}
    if not required_web_ui_files.issubset(seen):
        missing = sorted(required_web_ui_files - seen)
        fail(f"update archive {archive_name} is missing WebUI files: {', '.join(missing)}")
    if web_ui_identity_bytes is None:
        fail(f"update archive {archive_name} has an unreadable WebUI build identity")
    try:
        web_ui_identity = json.loads(web_ui_identity_bytes.decode("utf-8"))
    except (UnicodeDecodeError, json.JSONDecodeError) as exc:
        fail(f"update archive {archive_name} has an invalid WebUI build identity: {exc}")
    actual_web_ui_sha256 = web_ui_archive_hash(web_ui_files)
    if (not isinstance(web_ui_identity, dict)
            or web_ui_identity.get("product") != "v2rayN-WebUI"
            or web_ui_identity.get("sha256") != actual_web_ui_sha256
            or expected_web_ui_sha256 is not None and actual_web_ui_sha256 != expected_web_ui_sha256):
        fail(f"update archive {archive_name} WebUI identity does not match its static files or manifest")
    return actual_web_ui_sha256


def package_entry(dist: Path, repository: str, version: str, rid: str) -> dict:
    path = dist / app_asset_name(rid)
    data = path.read_bytes()
    return {
        "rid": rid,
        "asset": path.name,
        "url": asset_url(repository, version, path.name),
        "sha256": hashlib.sha256(data).hexdigest(),
        "size": len(data),
    }


def build_manifest(
    dist: Path,
    version: str,
    repository: str,
    commit: str,
    build_date: str,
    excluded_rids: list[str] | None = None,
) -> dict:
    if not VERSION_RE.match(version):
        fail(f"release version must be a semantic version, got: {version}")
    if not REPOSITORY_RE.match(repository):
        fail(f"invalid release repository: {repository}")
    if not commit or commit == "unknown":
        fail("the manifest requires a real commit identity")
    if not build_date or build_date == "unknown":
        fail("the manifest requires a real build date")
    rids = release_rids(excluded_rids)
    require_release_files(dist, rids)
    web_ui_digests = {
        verify_app_archive_identity(
            dist / app_asset_name(rid), rid, version, commit, build_date, require_web_ui=True
        )
        for rid in rids
    }
    if len(web_ui_digests) != 1 or None in web_ui_digests:
        fail("the runtime update archives do not contain the same valid WebUI build")
    web_ui_sha256 = next(iter(web_ui_digests))
    return {
        "product": PRODUCT,
        "version": version,
        "commit": commit,
        "buildDate": build_date,
        "webUiSha256": web_ui_sha256,
        "packages": [package_entry(dist, repository, version, rid) for rid in rids],
    }


def verify_manifest(
    manifest_path: Path,
    dist: Path,
    repository: str | None,
    version: str | None = None,
    excluded_rids: list[str] | None = None,
) -> None:
    rids = release_rids(excluded_rids)
    try:
        manifest = json.loads(manifest_path.read_text(encoding="utf-8"))
    except (OSError, json.JSONDecodeError) as exc:
        fail(f"could not read {manifest_path}: {exc}")
    if not isinstance(manifest, dict) or manifest.get("product") != PRODUCT:
        fail(f"{manifest_path} is not a {PRODUCT} manifest")
    manifest_version = manifest.get("version")
    if not isinstance(manifest_version, str) or not VERSION_RE.match(manifest_version):
        fail(f"{manifest_path} has an invalid version: {manifest_version!r}")
    if version is not None and manifest_version != version:
        fail(f"{manifest_path} version {manifest_version} does not match {version}")
    if not isinstance(manifest.get("commit"), str) or not manifest["commit"]:
        fail(f"{manifest_path} has no commit identity")
    if not isinstance(manifest.get("buildDate"), str) or not manifest["buildDate"]:
        fail(f"{manifest_path} has no build date")

    web_ui_sha256 = manifest.get("webUiSha256")
    if web_ui_sha256 is not None and (
        not isinstance(web_ui_sha256, str) or not re.fullmatch(r"[a-fA-F0-9]{64}", web_ui_sha256)
    ):
        fail(f"{manifest_path} has an invalid WebUI build identity")

    packages = manifest.get("packages")
    if not isinstance(packages, list) or len(packages) != len(rids):
        fail(f"{manifest_path} must contain exactly {len(rids)} packages")
    by_rid = {}
    for package in packages:
        if not isinstance(package, dict):
            fail(f"{manifest_path} contains a non-object package entry")
        rid = package.get("rid")
        if rid not in rids:
            fail(f"{manifest_path} contains a runtime identifier excluded from this release: {rid!r}")
        if rid in by_rid:
            fail(f"{manifest_path} contains duplicate runtime identifiers")
        asset = package.get("asset")
        if asset != app_asset_name(rid):
            fail(f"{manifest_path} has an unexpected asset for {rid}: {asset!r}")
        path = dist / asset
        if not path.is_file() or path.stat().st_size == 0:
            fail(f"{manifest_path} references a missing or empty asset: {path}")
        data = path.read_bytes()
        digest = hashlib.sha256(data).hexdigest()
        if package.get("sha256") != digest:
            fail(f"{manifest_path} checksum does not match {asset}")
        if package.get("size") != len(data):
            fail(f"{manifest_path} size does not match {asset}")
        url = package.get("url")
        if not isinstance(url, str):
            fail(f"missing asset URL for {rid}")
        match = OFFICIAL_URL_RE.match(url)
        if not match or match.group("tag") != manifest_version or match.group("asset") != asset:
            fail(f"asset URL is not an official release URL for this tag: {url}")
        if repository is not None and not url.startswith(f"https://github.com/{repository}/"):
            fail(f"asset URL does not use repository {repository}: {url}")
        actual_web_ui_sha256 = verify_app_archive_identity(
            path, rid, manifest_version, manifest["commit"], manifest["buildDate"], web_ui_sha256
        )
        if web_ui_sha256 is not None and actual_web_ui_sha256 != web_ui_sha256:
            fail(f"WebUI identity in {asset} does not match the top-level manifest")
        by_rid[rid] = package

    for rid in rids:
        if rid not in by_rid:
            fail(f"{manifest_path} is missing runtime {rid}")
    require_release_files(dist, rids)



def write_manifest(args: argparse.Namespace) -> None:
    dist = Path(args.dist)
    manifest = build_manifest(dist, args.version, args.repository, args.commit, args.build_date, args.exclude_rid)
    output = Path(args.output)
    output.write_text(json.dumps(manifest, separators=(",", ":")) + "\n", encoding="utf-8")
    verify_manifest(output, dist, args.repository, args.version, args.exclude_rid)
    print(f"Wrote {output} for {PRODUCT} {args.version} ({args.repository})")


def verify_command(args: argparse.Namespace) -> None:
    verify_manifest(Path(args.manifest), Path(args.dist), args.repository, args.version, args.exclude_rid)
    print(f"Verified {args.manifest}")


def main(argv: list[str]) -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    subparsers = parser.add_subparsers(dest="command", required=True)

    write_parser = subparsers.add_parser("write", help="write WebAPI-update.json from the packaged assets")
    write_parser.add_argument("--version", required=True)
    write_parser.add_argument("--repository", required=True)
    write_parser.add_argument("--commit", required=True)
    write_parser.add_argument("--build-date", required=True)
    write_parser.add_argument("--dist", required=True)
    write_parser.add_argument("--output", required=True)
    write_parser.add_argument("--exclude-rid", action="append", choices=sorted(ASSETS), default=[],
                              help="omit a runtime identifier from the manifest; may be repeated")
    write_parser.set_defaults(func=write_manifest)

    verify_parser = subparsers.add_parser("verify", help="verify WebAPI-update.json against the packaged assets")
    verify_parser.add_argument("--manifest", required=True)
    verify_parser.add_argument("--dist", required=True)
    verify_parser.add_argument("--repository")
    verify_parser.add_argument("--version", help="require the manifest to match this release version")
    verify_parser.add_argument("--exclude-rid", action="append", choices=sorted(ASSETS), default=[],
                               help="omit a runtime identifier from the manifest; may be repeated")
    verify_parser.set_defaults(func=verify_command)

    args = parser.parse_args(argv)
    args.func(args)


if __name__ == "__main__":
    main(sys.argv[1:])
