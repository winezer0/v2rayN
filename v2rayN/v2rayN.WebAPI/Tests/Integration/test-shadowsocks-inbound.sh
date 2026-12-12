#!/usr/bin/env bash
# Core interoperability check using temporary loopback TCP/UDP targets.
# The SS listener binds all IPv4 interfaces; temporary credentials and routing keep the test isolated.
set -euo pipefail

if [[ $# -ne 2 && $# -ne 4 ]]; then
    echo "Usage: bash $0 <sing-box-binary> <xray-binary> [<mihomo-binary> <generated-fixtures-directory>]" >&2
    exit 2
fi

sing_box_bin="$(realpath -- "$1")"
xray_bin="$(realpath -- "$2")"
mihomo_bin=""
fixtures=""
if [[ $# -eq 4 ]]; then
    mihomo_bin="$(realpath -- "$3")"
    fixtures="$(realpath -- "$4")"
    python3 -c 'import yaml' # PyYAML is needed only for generated Mihomo fixtures.
fi
for core_bin in "$sing_box_bin" "$xray_bin"; do
    if [[ ! -x "$core_bin" ]]; then
        echo "Core binary is missing or not executable: $core_bin" >&2
        exit 2
    fi
done
command -v curl >/dev/null
command -v python3 >/dev/null

test_dir="$(mktemp -d /tmp/v2rayn-ss-e2e.XXXXXX)"
ss_method="chacha20-ietf-poly1305"
udp_mode=true
fixture_suffix=""
ss_password=""
expected_body="v2rayN Shadowsocks inbound connection succeeded"
expected_udp_body="v2rayN Shadowsocks UDP echo succeeded"
http_pid=""
udp_pid=""
server_pid=""
client_pid=""

stop_process() {
    local process_id="$1"
    if [[ -n "$process_id" ]] && kill -0 "$process_id" 2>/dev/null; then
        kill "$process_id" 2>/dev/null || true
        wait "$process_id" 2>/dev/null || true
    fi
}

cleanup() {
    stop_process "$client_pid"
    stop_process "$server_pid"
    stop_process "$http_pid"
    stop_process "$udp_pid"
    rm -rf -- "$test_dir"
}

trap cleanup EXIT
trap 'exit 130' INT TERM

python3 - "$test_dir/ports" <<'PY'
import socket
import sys

ports = []
while len(ports) < 4:
    with socket.socket(socket.AF_INET, socket.SOCK_STREAM) as listener:
        listener.bind(("127.0.0.1", 0))
        port = listener.getsockname()[1]
    if port not in ports:
        ports.append(port)

with open(sys.argv[1], "w", encoding="ascii") as port_file:
    port_file.write(" ".join(map(str, ports)) + "\n")
PY
read -r ss_port client_port http_port udp_echo_port < "$test_dir/ports"

mkdir "$test_dir/www"
cat > "$test_dir/www/index.html" <<EOF
$expected_body
EOF
python3 -m http.server "$http_port" --bind 127.0.0.1 --directory "$test_dir/www" >"$test_dir/http.log" 2>&1 &
http_pid=$!
cat > "$test_dir/udp_echo.py" <<'PY'
import socket
import sys

port = int(sys.argv[1])
ready_file = sys.argv[2]
with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as echo_socket:
    echo_socket.bind(("127.0.0.1", port))
    with open(ready_file, "w", encoding="ascii"):
        pass
    while True:
        payload, address = echo_socket.recvfrom(65535)
        echo_socket.sendto(payload, address)
PY
python3 "$test_dir/udp_echo.py" "$udp_echo_port" "$test_dir/udp-ready" >"$test_dir/udp.log" 2>&1 &
udp_pid=$!
for attempt in {1..40}; do
    if [[ -f "$test_dir/udp-ready" ]]; then
        break
    fi
    sleep 0.05
done
if [[ ! -f "$test_dir/udp-ready" ]]; then
    echo "UDP echo server failed to start." >&2
    cat "$test_dir/udp.log" >&2
    exit 1
fi
cat > "$test_dir/test_udp_client.py" <<'PY'
import ipaddress
import socket
import struct
import sys

client_port = int(sys.argv[1])
destination_port = int(sys.argv[2])
expected_payload = sys.argv[3].encode("ascii")


def recv_exact(stream, length):
    data = bytearray()
    while len(data) < length:
        chunk = stream.recv(length - len(data))
        if not chunk:
            raise RuntimeError("SOCKS control connection closed unexpectedly")
        data.extend(chunk)
    return bytes(data)


def decode_address(data, index):
    address_type = data[index]
    index += 1
    if address_type == 1:
        address = socket.inet_ntop(socket.AF_INET, data[index:index + 4])
        index += 4
    elif address_type == 3:
        length = data[index]
        index += 1
        address = data[index:index + length].decode("idna")
        index += length
    elif address_type == 4:
        address = socket.inet_ntop(socket.AF_INET6, data[index:index + 16])
        index += 16
    else:
        raise RuntimeError(f"Unsupported SOCKS address type: {address_type}")
    port = struct.unpack("!H", data[index:index + 2])[0]
    return address, port, index + 2


with socket.create_connection(("127.0.0.1", client_port), timeout=3) as control:
    control.settimeout(3)
    control.sendall(b"\x05\x01\x00")
    if recv_exact(control, 2) != b"\x05\x00":
        raise RuntimeError("SOCKS5 client did not accept no-auth negotiation")

    control.sendall(b"\x05\x03\x00\x01\x00\x00\x00\x00\x00\x00")
    response_header = recv_exact(control, 4)
    if response_header[:2] != b"\x05\x00":
        raise RuntimeError(f"SOCKS5 UDP associate failed: {response_header!r}")
    if response_header[3] == 1:
        response = response_header + recv_exact(control, 6)
    elif response_header[3] == 4:
        response = response_header + recv_exact(control, 18)
    elif response_header[3] == 3:
        address_length = recv_exact(control, 1)
        response = response_header + address_length + recv_exact(control, address_length[0] + 2)
    else:
        raise RuntimeError(f"Unsupported SOCKS relay address type: {response_header[3]}")
    relay_address, relay_port, _ = decode_address(response, 3)
    if ipaddress.ip_address(relay_address).is_unspecified:
        relay_address = "127.0.0.1"

    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as udp_socket:
        udp_socket.settimeout(5)
        request = (
            b"\x00\x00\x00\x01"
            + socket.inet_aton("127.0.0.1")
            + struct.pack("!H", destination_port)
            + expected_payload
        )
        udp_socket.sendto(request, (relay_address, relay_port))
        response, _ = udp_socket.recvfrom(65535)

    if response[:3] != b"\x00\x00\x00":
        raise RuntimeError("SOCKS5 UDP response had an invalid header")
    _, _, payload_index = decode_address(response, 3)
    if response[payload_index:] != expected_payload:
        raise RuntimeError("UDP echo payload did not match")

print("UDP echo returned the original payload")
PY

write_client_config() {
    local client_config="$1"
    local remote_port="$2"
    cat > "$client_config" <<EOF
{
  "log": { "level": "error", "timestamp": false },
  "inbounds": [
    {
      "type": "socks",
      "tag": "client-socks",
      "listen": "127.0.0.1",
      "listen_port": $client_port
    }
  ],
  "outbounds": [
    {
      "type": "shadowsocks",
      "tag": "ss-client",
      "server": "127.0.0.1",
      "server_port": $remote_port,
      "method": "$ss_method",
      "password": "$ss_password"
    }
  ],
  "route": { "final": "ss-client" }
}
EOF
}

run_connection_test() {
    python3 - "$test_dir/password" "$ss_method" <<'PY'
import base64, secrets, sys
length = 16 if sys.argv[2] == "2022-blake3-aes-128-gcm" else 32
with open(sys.argv[1], "w", encoding="ascii") as output:
    output.write(base64.b64encode(secrets.token_bytes(length)).decode() + "\n")
PY
    IFS= read -r ss_password < "$test_dir/password"
    local core_name="$1"
    local core_bin="$2"
    local core_config="$test_dir/$core_name-server.json"
    local client_config="$test_dir/$core_name-client.json"
    local core_log="$test_dir/$core_name-server.log"
    local client_log="$test_dir/$core_name-client.log"
    local response_file="$test_dir/$core_name-response.txt"
    local curl_error="$test_dir/$core_name-curl.log"
    local udp_error="$test_dir/$core_name-udp.log"

    if [[ "$core_name" == "mihomo" ]]; then
        python3 - "$fixtures/$ss_method-$binding$fixture_suffix.yaml" "$core_config" "$ss_port" "$test_dir/password" <<'PY'
import sys
import yaml
with open(sys.argv[1], encoding="utf-8") as source:
    config = yaml.safe_load(source)
config["external-controller"] = ""
ss = next(item for item in config["listeners"] if item["type"] == "shadowsocks")
ss["port"] = int(sys.argv[3])
with open(sys.argv[4], encoding="ascii") as password:
    ss["password"] = password.read().strip()
with open(sys.argv[2], "w", encoding="utf-8") as output:
    yaml.safe_dump(config, output)
PY
        "$core_bin" -t -f "$core_config" -d "$test_dir"
    elif [[ "$core_name" == "xray" ]]; then
        cat > "$core_config" <<EOF
{
  "log": { "loglevel": "warning" },
  "inbounds": [
    {
      "listen": "0.0.0.0",
      "port": $ss_port,
      "protocol": "shadowsocks",
      "tag": "shadowsocks",
      "settings": {
        "method": "$ss_method",
        "password": "$ss_password",
        "network": "tcp,udp"
      }
    }
  ],
  "outbounds": [
    {
      "protocol": "freedom",
      "tag": "direct",
      "settings": {
        "finalRules": [
          {
            "action": "allow",
            "network": "tcp",
            "port": $http_port,
            "ip": [ "127.0.0.1/32" ]
          },
          {
            "action": "allow",
            "network": "udp",
            "port": $udp_echo_port,
            "ip": [ "127.0.0.1/32" ]
          }
        ]
      }
    }
  ],
  "routing": {
    "rules": [
      { "type": "field", "inboundTag": [ "shadowsocks" ], "outboundTag": "direct" }
    ]
  }
}
EOF
        "$core_bin" run -test -c "$core_config"
    else
        cat > "$core_config" <<EOF
{
  "log": { "level": "error", "timestamp": false },
  "inbounds": [
    {
      "type": "shadowsocks",
      "tag": "shadowsocks",
      "listen": "0.0.0.0",
      "listen_port": $ss_port,
      "method": "$ss_method",
      "password": "$ss_password"
    }
  ],
  "outbounds": [
    { "type": "direct", "tag": "direct" },
    { "type": "block", "tag": "block" }
  ],
  "route": {
    "rules": [
      {
        "network": "tcp",
        "ip_cidr": [ "127.0.0.1/32" ],
        "port": $http_port,
        "action": "route",
        "outbound": "direct"
      },
      {
        "network": "udp",
        "ip_cidr": [ "127.0.0.1/32" ],
        "port": $udp_echo_port,
        "action": "route",
        "outbound": "direct"
      }
    ],
    "final": "block"
  }
}
EOF
        "$core_bin" check -c "$core_config"
    fi

    write_client_config "$client_config" "$ss_port"
    "$sing_box_bin" check -c "$client_config"

    if [[ "$core_name" == "mihomo" ]]; then
        "$core_bin" -f "$core_config" -d "$test_dir" >"$core_log" 2>&1 &
    else
        "$core_bin" run -c "$core_config" >"$core_log" 2>&1 &
    fi
    server_pid=$!
    "$sing_box_bin" run -c "$client_config" >"$client_log" 2>&1 &
    client_pid=$!

    for attempt in {1..20}; do
        if env -u HTTP_PROXY -u HTTPS_PROXY -u ALL_PROXY -u http_proxy -u https_proxy -u all_proxy \
            curl --silent --show-error --fail --connect-timeout 1 --max-time 2 --noproxy "" \
                --proxy "socks5h://127.0.0.1:$client_port" "http://127.0.0.1:$http_port/" \
                >"$response_file" 2>"$curl_error"; then
            if grep -Fqx "$expected_body" "$response_file"; then
                if [[ "$udp_mode" == true ]] && ! python3 "$test_dir/test_udp_client.py" "$client_port" "$udp_echo_port" "$expected_udp_body" 2>"$udp_error"; then
                    echo "FAIL: $core_name SS inbound TCP succeeded, but its UDP client round trip failed." >&2
                    cat "$core_log" "$client_log" "$udp_error" >&2
                    return 1
                fi
                echo "PASS: $core_name $ss_method SS inbound TCP succeeded; UDP forwarding enabled=$udp_mode on port $ss_port."
                if [[ "$udp_mode" == false ]]; then
                    python3 - "$ss_port" <<'PY'
import socket
import sys
with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as probe:
    probe.bind(("127.0.0.1", int(sys.argv[1])))
print("PASS: disabling SS UDP leaves no UDP listener on its port")
PY
                fi
                if [[ "$core_name" == "mihomo" ]]; then
                    env -u HTTP_PROXY -u HTTPS_PROXY -u ALL_PROXY -u http_proxy -u https_proxy -u all_proxy \
                        curl --silent --show-error --fail --max-time 5 --noproxy "" \
                        --proxy socks5h://127.0.0.1:33880 "http://127.0.0.1:$http_port/" | grep -Fqx "$expected_body"
                    python3 - "$ss_port" "$binding" <<'PY'
import socket
import subprocess
import sys
addresses = subprocess.check_output(["hostname", "-I"], text=True).split()
lan = next(address for address in addresses if ":" not in address and not address.startswith("127."))
def reachable(port):
    try:
        with socket.create_connection((lan, port), timeout=1):
            return True
    except OSError:
        return False
assert not reachable(33880), "Enabling SS LAN exposed the local SOCKS port"
assert reachable(int(sys.argv[1])) == (sys.argv[2] == "lan"), "SS LAN binding did not match its switch"
print("PASS: generated Mihomo SOCKS routing and independent LAN bindings")
PY
                fi
                stop_process "$client_pid"
                client_pid=""
                stop_process "$server_pid"
                server_pid=""
                return 0
            fi
        fi
        if ! kill -0 "$server_pid" 2>/dev/null || ! kill -0 "$client_pid" 2>/dev/null; then
            break
        fi
        sleep 0.25
    done

    echo "FAIL: $core_name SS inbound did not return the expected local HTTP response." >&2
    cat "$core_log" "$client_log" "$curl_error" >&2
    return 1
}

for ss_method in aes-128-gcm aes-256-gcm chacha20-ietf-poly1305 2022-blake3-aes-128-gcm 2022-blake3-aes-256-gcm 2022-blake3-chacha20-poly1305; do
    run_connection_test "sing-box" "$sing_box_bin"
    run_connection_test "xray" "$xray_bin"
done
if [[ -n "$mihomo_bin" ]]; then
    for ss_method in aes-128-gcm aes-256-gcm chacha20-ietf-poly1305 2022-blake3-aes-128-gcm 2022-blake3-aes-256-gcm 2022-blake3-chacha20-poly1305; do
        for binding in local lan; do
            run_connection_test "mihomo" "$mihomo_bin"
        done
    done
    ss_method=chacha20-ietf-poly1305
    binding=local
    udp_mode=false
    fixture_suffix=-tcp
    run_connection_test "mihomo" "$mihomo_bin"
fi
