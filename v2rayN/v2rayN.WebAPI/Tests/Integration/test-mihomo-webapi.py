#!/usr/bin/env python3
"""Exercise a real Mihomo subscription through WebAPI and its SOCKS/SS listeners.

Requires an existing selected SOCKS5 upstream and enabled SS inbound. Credentials
are read through the authenticated API and never printed. Restores selection and
removes the temporary subscription on exit. Uses curl and the installed sing-box.
"""
import argparse
import base64
import http.server
import ipaddress
import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import threading
import time
import urllib.error
import urllib.parse
import urllib.request


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("deployment", type=Path)
    parser.add_argument("--url", default="http://127.0.0.1:5080")
    parser.add_argument("--inspect-seconds", type=int, default=0, help="Keep Mihomo selected briefly for browser inspection")
    args = parser.parse_args()
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    token = None

    def api(path, body=None, method=None, authenticated=True):
        headers = {"Content-Type": "application/json"}
        if authenticated and token:
            headers["X-Session-Token"] = token
        request = urllib.request.Request(args.url + path, headers=headers, method=method,
                                         data=None if body is None else json.dumps(body).encode())
        with opener.open(request, timeout=30) as response:
            result = json.load(response)
            assert result.get("success"), result.get("code")
            return result.get("data")

    key = next(line.split("=", 1)[1].strip().strip('"') for line in
               (args.deployment / ".env").read_text().splitlines()
               if line.startswith("V2RAYN_WEB_API_KEY="))
    token = api("/api/auth/login", {"key": key}, authenticated=False)["token"]
    original = api("/api/status")
    original_id = original["currentProfileId"]
    upstream = api("/api/profiles/" + original_id)
    assert str(upstream["configType"]).lower() == "socks", "Select a SOCKS5 upstream before this test"
    settings = api("/api/settings")
    assert settings["inbound"]["shadowsocks"]["enabled"], "Enable SS before this test"
    subscription = {
        "mode": "rule", "proxies": [{
            "name": "qa-upstream", "type": "socks5", "server": upstream["address"],
            "port": upstream["port"], "username": upstream.get("username", ""),
            "password": upstream.get("password", ""),
        }],
        "proxy-groups": [{"name": "qa-selected", "type": "select", "proxies": ["qa-upstream"]}],
        "rules": ["MATCH,qa-selected"],
    }

    class Handler(http.server.BaseHTTPRequestHandler):
        def do_GET(self):
            content = json.dumps(subscription).encode()
            self.send_response(200)
            self.send_header("Content-Type", "application/yaml")
            self.send_header("Content-Length", str(len(content)))
            self.end_headers()
            self.wfile.write(content)

        def log_message(self, *_):
            pass

    server = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Handler)
    threading.Thread(target=server.serve_forever, daemon=True).start()
    subscription_id = None
    client = None
    clean_env = {key: value for key, value in os.environ.items()
                 if key.lower() not in ("http_proxy", "https_proxy", "all_proxy", "no_proxy")}

    def exit_ip(port):
        result = subprocess.run([
            "curl", "--silent", "--show-error", "--fail", "--max-time", "20", "--noproxy", "",
            "--proxy", f"socks5h://127.0.0.1:{port}", "https://api.ipify.org",
        ], env=clean_env, capture_output=True, text=True, check=True)
        return str(ipaddress.ip_address(result.stdout.strip()))

    try:
        created = api("/api/subscriptions", {
            "remarks": "Mihomo integration QA", "enabled": True, "customCoreType": "mihomo",
            "url": f"http://127.0.0.1:{server.server_port}/subscription.yaml",
        })
        subscription_id = created["id"]
        api(f"/api/subscriptions/{subscription_id}/update?useProxy=false", {}, "POST")

        def wait_profile():
            deadline = time.monotonic() + 20
            while time.monotonic() < deadline:
                profiles = api("/api/profiles?subscriptionId=" + subscription_id)
                if profiles:
                    return profiles[0]
                time.sleep(0.2)
            raise AssertionError("Mihomo subscription did not produce a profile")

        profile = wait_profile()
        api(f"/api/profiles/{profile['indexId']}/select", {}, "POST")
        status = api("/api/status")
        assert status["coreRunning"] and status["coreType"].lower() == "mihomo", "Mihomo did not start"
        assert all(item["listening"] for item in status["listeners"]), "A managed listener is missing"
        assert settings["options"]["shadowsocksMethodsByCore"]["mihomo"], "Mihomo capability not advertised"
        mixed = next(item for item in status["listeners"] if item["name"] == "local")
        ss = next(item for item in status["listeners"] if item["name"] == "shadowsocks")
        socks_ip = exit_ip(mixed["port"])
        print("PASS: Mihomo subscription -> SOCKS5 -> selected upstream; exit IP:", socks_ip, flush=True)
        shared = api("/api/settings/inbound/shadowsocks/share", {"address": "127.0.0.1", "remarks": "QA"})
        uri = urllib.parse.urlsplit(shared["url"])
        credentials = base64.urlsafe_b64decode(uri.username + "=" * (-len(uri.username) % 4)).decode()
        method, password = credentials.split(":", 1)
        with socket.socket() as probe:
            probe.bind(("127.0.0.1", 0))
            client_port = probe.getsockname()[1]
        with tempfile.TemporaryDirectory(prefix="v2rayn-mihomo-api-") as directory:
            directory = Path(directory)
            config = directory / "client.json"
            config.write_text(json.dumps({
                "log": {"level": "error"},
                "inbounds": [{"type": "socks", "listen": "127.0.0.1", "listen_port": client_port}],
                "outbounds": [{"type": "shadowsocks", "server": "127.0.0.1", "server_port": ss["port"],
                               "method": method, "password": password}],
            }))
            with (directory / "client.log").open("w") as log:
                client = subprocess.Popen([str(args.deployment / "bin/sing_box/sing-box"), "run", "-c", str(config)],
                                          stdout=log, stderr=log, env=clean_env)
                time.sleep(0.3)
                ss_ip = exit_ip(client_port)
                assert ss_ip == socks_ip, "SOCKS and SS used different upstream exits"
                print("PASS: generated SS share link -> SS client -> Mihomo rules -> same exit:", ss_ip, flush=True)
                api(f"/api/subscriptions/{subscription_id}/update?useProxy=false", {}, "POST")
                deadline = time.monotonic() + 15
                while api("/api/operations") and time.monotonic() < deadline:
                    time.sleep(0.2)
                refreshed = wait_profile()
                api(f"/api/profiles/{refreshed['indexId']}/select", {}, "POST")
                api("/api/core/restart", {}, "POST")
                assert exit_ip(client_port) == socks_ip, "Subscription refresh changed SS forwarding"
                print("PASS: subscription refresh and Core restart retain SS forwarding", flush=True)
                if args.inspect_seconds > 0:
                    print("Browser inspection ready; cleanup follows automatically.", flush=True)
                    time.sleep(min(args.inspect_seconds, 120))
                client.terminate()
                client.wait(timeout=5)
                client = None
    finally:
        if client is not None:
            client.terminate()
            client.wait(timeout=5)
        try:
            api(f"/api/profiles/{original_id}/select", {}, "POST")
            if not original["coreRunning"]:
                api("/api/core/stop", {}, "POST")
            if subscription_id:
                profiles = api("/api/profiles?subscriptionId=" + subscription_id)
                if profiles:
                    api("/api/profiles", {"profileIds": [profile["indexId"] for profile in profiles]}, "DELETE")
                api("/api/subscriptions/" + subscription_id, method="DELETE")
            print("Restored original profile and removed temporary subscription.", flush=True)
        finally:
            server.shutdown()


if __name__ == "__main__":
    main()
