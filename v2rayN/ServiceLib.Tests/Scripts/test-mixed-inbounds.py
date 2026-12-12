#!/usr/bin/env python3
"""Exercise exported MixedInboundTests configurations against real cached cores.

Run the targeted .NET tests with V2RAYN_MIXED_TEST_FIXTURES set first.
No Internet or host proxy is used: all targets are local TCP/UDP echo servers.
"""
import argparse
import base64
import http.server
import os
from pathlib import Path
import socket
import struct
import subprocess
import tempfile
import threading
import time


def receive(sock, size):
    data = b""
    while len(data) < size:
        part = sock.recv(size - len(data))
        if not part:
            raise ConnectionError("Connection closed")
        data += part
    return data


def socks(port, command, target_port, authenticated, credentials=("qa-user", "qa-password")):
    sock = socket.create_connection(("127.0.0.1", port), timeout=2)
    sock.sendall(b"\x05\x01" + (b"\x02" if authenticated else b"\x00"))
    reply = receive(sock, 2)
    if reply[1] == 255:
        sock.close()
        raise PermissionError("Authentication rejected")
    if reply[1] == 2:
        if not authenticated:
            sock.close()
            raise PermissionError("Server requires credentials")
        user, password = (value.encode() for value in credentials)
        sock.sendall(b"\x01" + bytes([len(user)]) + user + bytes([len(password)]) + password)
        if receive(sock, 2) != b"\x01\x00":
            raise PermissionError("Credentials rejected")
    sock.sendall(b"\x05" + bytes([command]) + b"\x00\x01\x7f\x00\x00\x01" + struct.pack("!H", target_port))
    reply = receive(sock, 4)
    if reply[1] != 0:
        sock.close()
        raise ConnectionError("SOCKS request rejected")
    size = {1: 4, 4: 16}.get(reply[3])
    if size is None:
        size = receive(sock, 1)[0]
    address = receive(sock, size)
    relay_port = struct.unpack("!H", receive(sock, 2))[0]
    return sock, relay_port


def http_proxy(port, target_port, credentials):
    with socket.create_connection(("127.0.0.1", port), timeout=2) as sock:
        auth = "Proxy-Authorization: Basic " + base64.b64encode(credentials.encode()).decode() + "\r\n" if credentials else ""
        sock.sendall((f"GET http://127.0.0.1:{target_port}/ HTTP/1.1\r\nHost: 127.0.0.1:{target_port}\r\n{auth}Connection: close\r\n\r\n").encode())
        output = b""
        while True:
            try:
                chunk = sock.recv(4096)
            except ConnectionResetError:
                if not output:
                    raise
                break
            if not chunk:
                break
            output += chunk
        return output


class HttpEcho(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_response(200)
        self.end_headers()
        self.wfile.write(b"mixed-inbound-verified")
    def log_message(self, *_):
        pass


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--fixtures", type=Path, required=True)
    parser.add_argument("--cores", type=Path, required=True)
    args = parser.parse_args()
    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), HttpEcho)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    udp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    udp.bind(("127.0.0.1", 0))
    def echo_udp():
        while True:
            try:
                data, address = udp.recvfrom(4096)
                udp.sendto(data, address)
            except OSError:
                break
    threading.Thread(target=echo_udp, daemon=True).start()
    udp_port = udp.getsockname()[1]
    core_files = {"Xray": "xray/xray", "sing_box": "sing_box/sing-box", "mihomo": "mihomo/mihomo"}
    # Refuse to reuse a listener belonging to another process.
    for port in [33880, 33890]:
        with socket.socket() as probe:
            probe.bind(("0.0.0.0", port))
    cases = sorted(args.fixtures.glob("*.*"))
    assert len(cases) == 12, f"Expected 12 fixtures, found {len(cases)}"
    for fixture in cases:
        core, auth_value, udp_value = fixture.stem.split("-")
        authenticated, udp_enabled = auth_value == "True", udp_value == "True"
        binary = args.cores / core_files[core]
        with tempfile.TemporaryDirectory(prefix="v2rayn-mixed-core-") as work, tempfile.TemporaryFile() as log:
            command = [str(binary)]
            command += ["-d", work, "-f", str(fixture)] if core == "mihomo" else ["run", "-c", str(fixture)]
            process = subprocess.Popen(command, cwd=work, stdout=log, stderr=log, env={**os.environ, "XRAY_LOCATION_ASSET": str(args.cores / "xray")})
            try:
                for _ in range(100):
                    if process.poll() is not None:
                        log.seek(0)
                        raise AssertionError(log.read().decode(errors="replace"))
                    try:
                        with socket.create_connection(("127.0.0.1", 33890), timeout=.1):
                            break
                    except OSError:
                        time.sleep(.05)
                else:
                    raise AssertionError("Core listener did not become ready")
                # Base remains loopback; extra is a separate all-interface binding.
                with socket.socket() as probe:
                    try:
                        probe.bind(("0.0.0.0", 33890))
                        raise AssertionError("Extra listener did not bind all interfaces")
                    except OSError:
                        pass
                local_credentials = "qa-user:qa-password" if not authenticated else "subscription:secret" if core == "mihomo" else ""
                assert b"mixed-inbound-verified" in http_proxy(33880, server.server_port, local_credentials), fixture.name
                if local_credentials:
                    assert b"mixed-inbound-verified" not in http_proxy(33880, server.server_port, "")
                control, _ = socks(33880, 1, server.server_port, bool(local_credentials),
                                   tuple(local_credentials.split(":", 1)) if local_credentials else ("", ""))
                with control:
                    control.sendall(b"GET / HTTP/1.0\r\n\r\n")
                    assert b"mixed-inbound-verified" in b"".join(iter(lambda: control.recv(4096), b""))
                credentials = "qa-user:qa-password" if authenticated else ""
                assert b"mixed-inbound-verified" in http_proxy(33890, server.server_port, credentials), fixture.name
                if authenticated:
                    assert b"mixed-inbound-verified" not in http_proxy(33890, server.server_port, "")
                    try:
                        control, _ = socks(33890, 1, server.server_port, False)
                    except (PermissionError, ConnectionError, OSError):
                        pass
                    else:
                        control.close()
                        raise AssertionError("Unauthenticated SOCKS connection was accepted")
                control, _ = socks(33890, 1, server.server_port, authenticated)
                with control:
                    control.sendall(b"GET / HTTP/1.0\r\n\r\n")
                    response = b""
                    while True:
                        chunk = control.recv(4096)
                        if not chunk:
                            break
                        response += chunk
                    assert b"mixed-inbound-verified" in response
                forwarded = False
                try:
                    control, relay_port = socks(33890, 3, 0, authenticated)
                    with control, socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as client:
                        client.settimeout(.7)
                        payload = b"\x00\x00\x00\x01\x7f\x00\x00\x01" + struct.pack("!H", udp_port) + b"mixed-udp-verified"
                        client.sendto(payload, ("127.0.0.1", relay_port))
                        forwarded = client.recv(4096).endswith(b"mixed-udp-verified")
                except (OSError, ConnectionError):
                    pass
                assert forwarded == udp_enabled, f"{fixture.name}: UDP forwarding {forwarded}, expected {udp_enabled}"
                print(f"PASS {fixture.name}: HTTP + SOCKS5 + auth + UDP")
            except Exception:
                log.seek(0)
                print(log.read().decode(errors="replace"))
                raise
            finally:
                process.terminate()
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()
    server.shutdown()
    udp.close()
    print(f"All {len(cases)} real-core cases passed")


if __name__ == "__main__":
    main()
