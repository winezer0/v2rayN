#!/usr/bin/env python3
"""Exercise local-address protections through real Xray, sing-box and Mihomo listeners.

Generate fixtures first with LocalAccessProtectionMatrixTests and
V2RAYN_LOCAL_ACCESS_TEST_FIXTURES set. DNS host mappings in the fixtures send
test domains to IPv4 loopback, IPv6 loopback and the current interface IPv4.
"""
import argparse
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import ipaddress
import json
import os
from pathlib import Path
import socket
import struct
import subprocess
import tempfile
import threading
import time


MARKER = b"local-access-runtime-ok"
MAIN_PORT = 33880
ADDITIONAL_PORT = 33890
SHADOWSOCKS_PORT = 33891
USER_PORT = 33892
CLIENT_SOCKS_PORT = 33900
LOOPBACK_V4_HOST = "local-access-loopback.test"
LOOPBACK_V6_HOST = "local-access-loopback-v6.test"
INTERFACE_V4_HOST = "local-access-interface.test"


class EchoHandler(BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_response(200)
        self.send_header("Content-Length", str(len(MARKER)))
        self.end_headers()
        self.wfile.write(MARKER)

    def log_message(self, *_):
        pass


class IPv6HTTPServer(ThreadingHTTPServer):
    address_family = socket.AF_INET6

    def server_bind(self):
        self.socket.setsockopt(socket.IPPROTO_IPV6, socket.IPV6_V6ONLY, 1)
        super().server_bind()


def wait_for_listener(port, process, log, timeout=10):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        if process.poll() is not None:
            log.seek(0)
            raise AssertionError(log.read().decode(errors="replace"))
        try:
            with socket.create_connection(("127.0.0.1", port), timeout=.2):
                return
        except OSError:
            time.sleep(.05)
    raise AssertionError(f"Listener on port {port} did not become ready")


def socks_request(port, hostname, target_port):
    """Issue a domain-name SOCKS5 request and return whether the HTTP marker arrived."""
    sock = socket.create_connection(("127.0.0.1", port), timeout=4)
    sock.settimeout(5)
    try:
        sock.sendall(b"\x05\x01\x00")
        if receive(sock, 2) != b"\x05\x00":
            return False
        try:
            address = ipaddress.ip_address(hostname)
        except ValueError:
            host = hostname.encode("ascii")
            address_type = b"\x03" + bytes([len(host)]) + host
        else:
            address_type = (b"\x01" + address.packed if address.version == 4
                            else b"\x04" + address.packed)
        sock.sendall(b"\x05\x01\x00" + address_type + struct.pack("!H", target_port))
        reply = receive(sock, 4)
        if reply[1] != 0:
            return False
        address_size = {1: 4, 4: 16}.get(reply[3])
        if address_size is None:
            address_size = receive(sock, 1)[0]
        receive(sock, address_size + 2)
        sock.sendall(f"GET / HTTP/1.0\r\nHost: {hostname}\r\nConnection: close\r\n\r\n".encode())
        chunks = []
        while True:
            try:
                chunk = sock.recv(4096)
            except (ConnectionResetError, socket.timeout):
                break
            if not chunk:
                break
            chunks.append(chunk)
        return MARKER in b"".join(chunks)
    except (ConnectionError, OSError, socket.timeout):
        return False
    finally:
        sock.close()


def receive(sock, size):
    data = b""
    while len(data) < size:
        chunk = sock.recv(size - len(data))
        if not chunk:
            raise ConnectionError("SOCKS connection closed")
        data += chunk
    return data


def write_singbox_client_config(path):
    config = {
        "log": {"level": "error"},
        "inbounds": [{
            "type": "socks",
            "tag": "local-access-test-client",
            "listen": "127.0.0.1",
            "listen_port": CLIENT_SOCKS_PORT,
        }],
        "outbounds": [{
            "type": "shadowsocks",
            "tag": "test-server",
            "server": "127.0.0.1",
            "server_port": SHADOWSOCKS_PORT,
            "method": "aes-256-gcm",
            "password": "test-password",
        }],
        "route": {"final": "test-server"},
    }
    path.write_text(json.dumps(config), encoding="utf-8")


def core_command(core, binary, fixture, work):
    if core == "mihomo":
        return [str(binary), "-d", str(work), "-f", str(fixture)]
    return [str(binary), "run", "-c", str(fixture)]


def validate_fixtures(fixtures, cores):
    validated = 0
    for fixture, metadata in fixtures:
        core = metadata["core"]
        binary_name = {"Xray": "xray/xray", "sing_box": "sing_box/sing-box", "mihomo": "mihomo/mihomo"}[core]
        binary = cores / binary_name
        if os.name == "nt" and binary.with_suffix(".exe").exists():
            binary = binary.with_suffix(".exe")
        if core == "Xray":
            command = [str(binary), "run", "-test", "-c", str(fixture)]
            environment = {**os.environ, "XRAY_LOCATION_ASSET": str(cores / "xray")}
            result = subprocess.run(command, cwd=cores / "xray", env=environment,
                                    capture_output=True, text=True, timeout=30)
        elif core == "sing_box":
            result = subprocess.run([str(binary), "check", "-c", str(fixture)], cwd=cores,
                                    capture_output=True, text=True, timeout=30)
        else:
            with tempfile.TemporaryDirectory(prefix="v2rayn-mihomo-check-") as work:
                result = subprocess.run([str(binary), "-t", "-d", work, "-f", str(fixture)], cwd=work,
                                        capture_output=True, text=True, timeout=30)
        if result.returncode != 0:
            raise AssertionError(f"{fixture.name} failed {core} validation:\n{result.stdout}\n{result.stderr}")
        validated += 1
    assert validated == 24, f"Expected 24 validated config fixtures, found {validated}"
    print(f"All {validated} Xray/sing-box/Mihomo matrix configs passed native validation")


def verify_case(fixture, metadata, cores, servers):
    core = metadata["core"]
    access = {
        MAIN_PORT: metadata["mainAllowLocalAccess"],
        ADDITIONAL_PORT: metadata["additionalAllowLocalAccess"],
        CLIENT_SOCKS_PORT: metadata["shadowsocksAllowLocalAccess"],
    }
    binary_name = {"Xray": "xray/xray", "sing_box": "sing_box/sing-box", "mihomo": "mihomo/mihomo"}[core]
    binary = cores / binary_name
    if os.name == "nt" and binary.with_suffix(".exe").exists():
        binary = binary.with_suffix(".exe")

    with tempfile.TemporaryDirectory(prefix="v2rayn-local-access-core-") as temp_dir:
        work = Path(temp_dir)
        with tempfile.TemporaryFile() as log:
            environment = {**os.environ, "XRAY_LOCATION_ASSET": str(cores / "xray")}
            server = subprocess.Popen(core_command(core, binary, fixture, work), cwd=work,
                                      stdout=log, stderr=log, env=environment)
            client = None
            try:
                wait_for_listener(MAIN_PORT, server, log)
                wait_for_listener(ADDITIONAL_PORT, server, log)
                wait_for_listener(SHADOWSOCKS_PORT, server, log)
                wait_for_listener(USER_PORT, server, log)

                client_config = work / "shadowsocks-client.json"
                write_singbox_client_config(client_config)
                client_binary = cores / "sing_box/sing-box"
                if os.name == "nt" and client_binary.with_suffix(".exe").exists():
                    client_binary = client_binary.with_suffix(".exe")
                subprocess.run([str(client_binary),
                                "check", "-c", str(client_config)], check=True, cwd=work,
                               stdout=subprocess.DEVNULL, stderr=subprocess.PIPE, timeout=10)
                client = subprocess.Popen([str(client_binary), "run", "-c", str(client_config)], cwd=work,
                                          stdout=log, stderr=log, env=environment)
                wait_for_listener(CLIENT_SOCKS_PORT, client, log)

                targets = [
                    (LOOPBACK_V4_HOST, servers["ipv4"].server_port),
                    (LOOPBACK_V6_HOST, servers["ipv6"].server_port),
                    (INTERFACE_V4_HOST, servers["ipv4"].server_port),
                ]
                for port, allowed in access.items():
                    for hostname, target_port in targets:
                        actual = socks_request(port, hostname, target_port)
                        assert actual == allowed, (
                            f"{fixture.name}: port {port}, {hostname}: forwarded={actual}, expected={allowed}"
                        )

                # A user-owned listener is outside the managed scope and remains usable.
                # Use IP literals here so this check isolates inbound scoping from the host OS resolver.
                user_targets = [
                    ("127.0.0.1", servers["ipv4"].server_port),
                    ("::1", servers["ipv6"].server_port),
                    (metadata["interfaceIPv4"], servers["ipv4"].server_port),
                ]
                for hostname, target_port in user_targets:
                    assert socks_request(USER_PORT, hostname, target_port), (
                        f"{fixture.name}: unmanaged inbound failed for {hostname}"
                    )
                print(f"PASS {fixture.name}: managed flags, resolved local IPs, unmanaged inbound")
            except Exception:
                log.seek(0)
                print(log.read().decode(errors="replace"))
                raise
            finally:
                if client is not None:
                    client.terminate()
                    try:
                        client.wait(timeout=5)
                    except subprocess.TimeoutExpired:
                        client.kill()
                        client.wait()
                server.terminate()
                try:
                    server.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    server.kill()
                    server.wait()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--fixtures", type=Path, required=True)
    parser.add_argument("--cores", type=Path, required=True)
    args = parser.parse_args()

    ipv4 = ThreadingHTTPServer(("0.0.0.0", 0), EchoHandler)
    try:
        ipv6 = IPv6HTTPServer(("::", 0), EchoHandler)
    except OSError as error:
        ipv4.server_close()
        raise SystemExit(f"IPv6 loopback runtime verification requires IPv6 support: {error}")
    servers = {"ipv4": ipv4, "ipv6": ipv6}
    for server in servers.values():
        threading.Thread(target=server.serve_forever, daemon=True).start()

    for port in [MAIN_PORT, ADDITIONAL_PORT, SHADOWSOCKS_PORT, USER_PORT, CLIENT_SOCKS_PORT]:
        with socket.socket() as probe:
            try:
                probe.bind(("0.0.0.0", port))
            except OSError as error:
                for server in servers.values():
                    server.shutdown()
                    server.server_close()
                raise SystemExit(f"Port {port} must be free before runtime verification: {error}")

    # Runtime coverage uses the all-closed case and each independent allow switch.
    masks = {0, 1, 2, 4}
    fixtures = []
    for fixture in sorted(args.fixtures.glob("*-flags-*.*")):
        if fixture.suffix not in {".json", ".yaml"} or fixture.name.endswith(".meta.json"):
            continue
        metadata_path = fixture.with_name(fixture.stem + ".meta.json")
        if not metadata_path.exists():
            continue
        metadata = json.loads(metadata_path.read_text(encoding="utf-8"))
        if metadata["accessMask"] in masks:
            fixtures.append((fixture, metadata))
    assert len(fixtures) == 12, f"Expected 12 runtime fixtures, found {len(fixtures)}"

    try:
        validate_fixtures(
            [(fixture, json.loads(fixture.with_name(fixture.stem + ".meta.json").read_text(encoding="utf-8")))
             for fixture in sorted(args.fixtures.glob("*-flags-*.*"))
             if fixture.suffix in {".json", ".yaml"} and not fixture.name.endswith(".meta.json")],
            args.cores,
        )
        for fixture, metadata in fixtures:
            verify_case(fixture, metadata, args.cores, servers)
    finally:
        for server in servers.values():
            server.shutdown()
            server.server_close()
    print(f"All {len(fixtures)} real-core runtime cases passed")


if __name__ == "__main__":
    main()
