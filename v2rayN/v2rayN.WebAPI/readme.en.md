# v2rayN.WebAPI

[简体中文](readme.md) | [English](readme.en.md)

`v2rayN.WebAPI` is a headless ASP.NET Core host for v2rayN's existing `ServiceLib`. It exposes
REST APIs, authenticated SSE/runtime events, setup and sessions, settings and options,
profiles/subscriptions, routing and DNS, backups, updates, and the existing Core runtime bridge.
It runs without a browser or desktop session. The API has no dependency on
Vue, React, Vite, Node.js, npm, or any frontend manifest at runtime.

Publishing also builds the existing `v2rayN-WebUI` project with Node.js 22 and bundles its static
files with the API. The WebAPI serves that interface at `/` on the same origin as `/api`, so no
separate WebUI server or CORS configuration is needed for the bundled interface. Management actions
require a session: a same-origin loopback browser may use the opt-in local session, and other clients
sign in with the Management Key.

## Start the API

Linux x64 and ARM64 native installs and self-update packages require **glibc 2.39 or later**.

For a native install, unpack the API release ZIP and start the executable from its install
directory:

```sh
cp .env.example .env
chmod 600 .env
# Set V2RAYN_WEB_API_KEY in .env for supervised, container, or remote deployments.
./v2rayN.WebAPI --foreground
```

The API never opens a browser. On Linux, a terminal launch without flags starts the API in the
background, detached from the terminal, and prints its health endpoint. `--foreground` keeps it
attached and stops it safely with Ctrl+C, `--stop` stops the instance running for the same data
directory, and `--help` prints every option together with the common environment variables.
Detached children and later helper processes keep the launch context, so an instance started from a
terminal is never mistaken for a systemd-managed service (systemd exports `INVOCATION_ID` /
`JOURNAL_STREAM` to everything launched from such a terminal).

The default listener is `http://127.0.0.1:5080`. For a single-machine install, set
`V2RAYN_WEB_LOCAL_AUTH_BYPASS=true` to let the bundled same-origin WebUI request an ordinary API
session automatically from the local machine. The setting defaults to `false`. When enabled, all effective listeners are
rebound to `127.0.0.1`, preserving configured ports, HTTP/HTTPS schemes and certificate settings;
startup fails if a listener cannot be safely parsed. With it disabled, complete first-run
Management Key setup through the loopback WebUI as before. A native local install may leave
`V2RAYN_WEB_API_KEY` empty only when **all** listeners are loopback (`127.0.0.1`, `localhost`, or
`[::1]`).

For direct HTTPS access, configure a listener such as `https://0.0.0.0:5443` or an HTTPS
endpoint under `Kestrel:Endpoints`. If an effective HTTPS endpoint has no certificate configured,
WebAPI generates a self-signed certificate on first start and stores it at
`WebAPIData/webapi-https.pfx` under the install data directory. On Linux, the directory and
private key file are restricted to `0700` and `0600`. The certificate persists across restarts,
self-updates, and restores; enabling HTTPS does not add an HTTP listener. Browsers will warn that
the self-signed certificate is not trusted. Trust that certificate on your client or configure a
certificate of your own to remove the warning. To configure a PFX explicitly:

```dotenv
V2RAYN_WEB_API_KEY=set-a-strong-management-key
Kestrel__Endpoints__Https__Url=https://0.0.0.0:5443
Kestrel__Endpoints__Https__Certificate__Path=/path/to/webapi.pfx
Kestrel__Endpoints__Https__Certificate__Password=certificate-password
```

Background start/stop, self-update, and restore verify the local instance over the configured
protocol using the same certificate identity. These lifecycle operations do not require an
additional HTTP health port. A non-loopback listener still requires `V2RAYN_WEB_API_KEY`.

On Windows, extract a full-install ZIP, copy `.env.example` to `.env`, then start the executable in
that directory:

```powershell
Copy-Item .env.example .env
# Edit .env if you need to change the default listener or authentication settings.
.\v2rayN.WebAPI.exe --foreground
```

Open `http://127.0.0.1:5080/` to use the bundled WebUI. The `.env` file is optional when the
defaults are suitable.

For LAN / NAS / headless / container / systemd deployments, preconfigure
`V2RAYN_WEB_API_KEY`. Systemd and containers require it even on loopback. Any non-loopback
listener (including `0.0.0.0`, `[::]`, wildcard/hostname bindings, and LAN IPs) fails startup
without this environment Key, even if a Key was previously saved through local setup.
The check uses the effective ASP.NET Core configuration, including `ASPNETCORE_URLS`,
command-line `--urls`, `ASPNETCORE_HTTP_PORTS` / `ASPNETCORE_HTTPS_PORTS` (wildcard bindings),
and `Kestrel:Endpoints`, respecting their precedence. With multiple URLs, one non-loopback
listener is enough to require a Key; request Host headers never determine exposure.
For remote access, set a Key first and protect the service with HTTPS and a firewall/VPN or a
same-origin reverse proxy; do not expose it directly to the Internet.

`GET /api/health` is a non-sensitive health probe. After authentication, `GET /api/status`
reports the running Backend version, commit, runtime identifier, and runtime capability fields.
The API option endpoints (including `/api/editor-options` and DNS editor options) are authoritative
for values derived from ServiceLib; clients should consume these instead of copying enums or
option lists.

## Inbound listeners and Mihomo subscriptions

Ordinary node profiles use the protocol-to-Core mappings for Xray or sing-box. A full
Clash/Mihomo subscription can instead be imported with its custom Core set to `mihomo`.
Selecting that custom profile starts Mihomo and retains the subscription's proxy groups,
rules and DNS. It does not use the Xray/sing-box routing editor's rules.

Inbound settings separate the base mixed HTTP/SOCKS5 listener, an optional extra mixed
listener, and the optional Shadowsocks listener. The extra mixed listener has an explicit,
independent port and its own LAN, UDP and authentication switches. Empty passwords retain
saved credentials; settings responses expose only whether a password is configured.
The base listener also offers independent optional authentication, including when LAN access
is enabled. Enabling authentication requires valid username/password credentials; leaving a
password blank retains the saved value. Internal proxy downloads use these local credentials.
New extra mixed settings default to authentication enabled; existing explicit opt-outs and
legacy listener behavior are preserved. Both mixed listeners provide separate random username
and password buttons. Generation uses browser cryptographic randomness and only changes the
draft until it is saved.
An unset extra mixed port initially defaults to the base port plus one. Existing ports remain
unchanged when the base port changes; collisions still require an explicit correction.
Each listener has a Share button using the shared address picker, link output and QR dialog.
Mixed listeners export SOCKS5 links only. The authenticated, non-cacheable share endpoints
`POST /api/settings/inbound/mixed/{kind}/share` (`local` or `additional-mixed`),
`POST /api/settings/inbound/shadowsocks/share`, and
`POST /api/settings/inbound/vmess/share` generate links from saved settings on demand.
Their corresponding `GET .../share-options` endpoints list backend interface addresses;
The `POST /api/settings/inbound/public-ip` endpoint retrieves the server public IPv4 address.
clients behind NAT, containers or WSL may need a manually entered reachable address.
Legacy secondary-local or separate-LAN settings migrate without moving ports. If both were
enabled, settings require choosing which extra listener to retain before Core can start.

The mixed HTTP/SOCKS5 listener and the optional Shadowsocks listener work with Mihomo too.
Each SS port is user-selected. Its LAN switch is independent of the mixed listener:
disabled binds SS to `127.0.0.1`, enabled binds it to `0.0.0.0`. The SS UDP switch controls
its UDP socket. Enabling LAN access for the extra mixed listener does not change the base
listener's bind address. The extra listener uses its own authentication setting; the base
Mihomo listener retains inherited subscription/mixin authentication unless local authentication
is explicitly enabled. Share links use the same effective credentials as the managed listener.

Mihomo listeners named `v2rayn-local`, `v2rayn-local-secondary`, `v2rayn-lan`, and
`v2rayn-shadowsocks` are reserved for the application. They are regenerated after mixins,
and the old top-level `mixed-port` is disabled to prevent a second unmanaged mixed port.
Other subscription listeners are preserved. A collision with one of their ports/ranges
or a top-level proxy port rejects configuration generation; the Core log identifies the
conflicting port. SS uses Mihomo's normal rules/selected proxy groups, without a forced
outbound override. Explicit inbound-specific subscription rules remain subscription-owned.

`GET /api/settings` advertises `options.shadowsocksMethodsByCore`. The current common
methods are `aes-128-gcm`, `aes-256-gcm`, `chacha20-ietf-poly1305`,
`2022-blake3-aes-128-gcm`, `2022-blake3-aes-256-gcm`, and `2022-blake3-chacha20-poly1305`.
The password field and Generate key button form one input group. Generation uses the
browser cryptographic random source, fills only the draft, and takes effect on save.
SS2022 requires a single Base64-encoded key (16 bytes for AES-128, 32 for AES-256/ChaCha20);
saving, sharing and Core startup reject an incompatible key, including a retained old password.
Settings advertise `passwordCompatibleMethods` for the saved credential without returning it.
Changing the method preserves the draft key; incompatible credentials produce an inline error
and block saving until the user replaces or regenerates the key. Compatible keys are retained.
Unsupported Core or
custom-config combinations are rejected before a running Core is stopped. Other custom
full Xray/sing-box configurations are loaded as supplied and do not automatically receive
the managed SS settings. A pre-SOCKS front Core owns the managed listeners when configured.

The status API and settings page report the running listener addresses and ports separately
from edited settings. Readiness checks require every managed TCP listener and, for SS with
UDP enabled, its UDP socket. Sharing remains authenticated and generated on demand; ordinary
settings reads do not return the SS password.

For an isolated Core interoperability check, first build `ServiceLib.Tests`, run
`MihomoInboundTests` with `V2RAYN_MIHOMO_TEST_FIXTURES=/tmp/v2rayn-mihomo-fixtures`, then run:

```sh
bash Tests/Integration/test-shadowsocks-inbound.sh /path/to/sing-box /path/to/xray \
  /path/to/mihomo /tmp/v2rayn-mihomo-fixtures
```

The optional Mihomo cases require Python's PyYAML. They use generated configurations,
local TCP/UDP targets and explicit proxies, including LAN binding checks. For a deployed
API with a selected SOCKS upstream and SS already enabled, the following also imports a
temporary Mihomo subscription, compares real SOCKS/SS exit IPs, refreshes the subscription,
restarts the Core, and restores the original profile. It reads the Management Key from
the deployment's `.env` and never prints credentials:

```sh
python3 Tests/Integration/test-mihomo-webapi.py /path/to/deployment
```

## Authentication

- `V2RAYN_WEB_API_KEY` is the Management Key. Exchange it only at `POST /api/auth/login`.
- `V2RAYN_WEB_LOCAL_AUTH_BYPASS=true` enables `POST /api/auth/local-session` only when the actual TCP
  peer is IPv4 `127.0.0.1`, Host/Origin pass same-origin checks, and no forwarding headers are present.
  The issued token is an ordinary WebAPI session: protected REST and SSE requests use the existing
  `X-Session-Token` authentication policy, without an additional per-request source restriction.
- Set `BASIC_AUTH_ENABLE=true` with `BASIC_AUTH_USERNAME` and `BASIC_AUTH_PASSWORD` to enable an
  outer HTTP Basic gate for WebUI pages and API requests. There is no minimum password length.
  When enabled, every request, including loopback requests, must provide Basic credentials or receives
  the browser's native 401 sign-in prompt. Local passwordless sessions remain available after Basic
  authentication; set `BASIC_AUTH_ENABLE=false` or leave it unset to use local sign-in without a Basic
  prompt. `/api/health` and CORS `OPTIONS` preflights remain available without Basic credentials.
- Use HTTPS when exposing the Basic gate over a LAN or public network. Basic credentials are encoded,
  not encrypted, by HTTP itself. For reverse-proxy deployments, use a same-origin proxy and preserve
  forwarding headers so proxied requests cannot be mistaken for direct loopback requests.
- Enabling local passwordless sign-in forces the service to listen only on `127.0.0.1`, so other
  devices can no longer access it over the LAN.
- Local passwordless sign-in does not waive the Management Key startup requirement for non-loopback listeners,
  containers, or supervised deployments. Use the Security tab in the bundled WebUI to set a persistent
  Management Key after signing in locally, or configure `V2RAYN_WEB_API_KEY` in the environment.
- The WebUI sends its session token in `X-Session-Token`; protected API endpoints accept only this
  header. `Authorization` is reserved for HTTP Basic. Older `Authorization: Bearer` session requests
  are intentionally rejected. API clients must send the session token in `X-Session-Token`; when the
  Basic gate is enabled, also send the Basic credentials in `Authorization`.
- The Management Key is exchanged only at `POST /api/auth/login` and is not itself an API session token.
- `POST /api/auth/sse-ticket` returns a short-lived, one-time ticket for `/api/events`.
- Setup, login rate limits, session expiry/revocation, LAN/setup policy, DNS rebinding checks,
  and API authorization remain Backend-owned and apply equally to every client.
- The API never enables wildcard CORS. Client hosting and configuration are independent.

## Browser/client origins and strict CORS

An independently hosted browser client can connect directly to this API:

```ini
V2RAYN_WEB_API_KEY=<your-management-key>
V2RAYN_WEB_ALLOWED_ORIGINS=https://client.example.com,https://another.example.com
```

Unset/empty origins deny cross-origin API requests. Entries must be exact HTTP(S) origins
(scheme, host and port); paths, queries, fragments, credentials, empty list entries and wildcard
hosts are rejected at startup. Default ports are normalized. `https://good.example.com.evil.com`
does not match `https://good.example.com`. No forwarding headers are used to determine origin.

The origin guard rejects disallowed `Origin` requests before rate limiting, session authorization,
SSE-ticket consumption or mutations. Origin-less native clients and same-origin clients retain
their existing behavior and still require `X-Session-Token` for protected endpoints. Allowed-origin
OPTIONS preflights complete before session authorization. CORS supports GET, HEAD, POST, PUT, DELETE
and OPTIONS, `Authorization` / `X-Session-Token` / `Content-Type`, and exposes only
`Content-Disposition` for downloads. It does not enable credentials, cookies, wildcard origins
or blanket private-network preflight bypasses. SSE tickets and `/api/events` use the same policy.
The allowlist grants browser access, not authentication; trust every allowed browser/client origin.

A same-origin browser behind a TLS/path-prefix reverse proxy retains REST access even when
Kestrel sees an internal HTTP URL: browser-controlled `Sec-Fetch-Site: same-origin` identifies
that case. It does not grant CORS response headers, setup access or internal health diagnostics.
Same-site/cross-site browser requests still require an exact allowed origin. Native clients
cannot gain privileges by forging this header: they already have origin-less access and still
must authenticate with the same Management Key/session model.

First-run Management Key setup remains **direct loopback + localhost/loopback Host + no forwarding
headers**, and additionally requires same-origin (or an origin-less native request). Allowed CORS
origins cannot initialize a Management Key. `/api/setup/status` remains public and reports the
request-specific local-auth and setup permissions. LAN/remote/supervised deployment must configure
`V2RAYN_WEB_API_KEY` before startup. Local passwordless sign-in does not extend to standalone/cross-origin
WebUI clients.

HTTPS public dashboards connecting to HTTP localhost/LAN remain subject to browser Local
Network Access permissions and mixed-content restrictions. CORS cannot override them; verify
REST and native EventSource in the target browser. Some browsers block HTTP LAN even with
permission; use an HTTPS API or a same-origin reverse proxy. Never expose an unauthenticated/wildcard
listener or disable the existing listener/Management Key policies to work around browser limits.

When the published `wwwroot` contains the bundled UI, non-API paths serve its static files and `/`
opens the WebUI. A build published without WebUI assets returns 404 for `/`. The launcher prints the
API health endpoint of the instance it started; it never opens a browser or a client application.
The published package contains the built UI, while the running service does not need Node.js or a
separate frontend installation directory.

## Prerelease update preferences

Update checks and installs default to each target's entry in `CheckPreReleaseCoreTypes`;
the API self-update target is `v2rayN.WebAPI`, independent of Desktop's `v2rayN` and Core targets.
A missing list or entry defaults to stable releases. An explicit `preRelease=true` or `false`
overrides the preference only for that request; batches use each target's own preference.

`GET /api/core-updates` returns `checkPreReleaseCoreTypes`. Pass this list to
`PUT /api/core-updates/settings` to save independent preferences (an empty list disables them).
Targets not exposed by this updater retain their stored preferences. For older clients that
omit the list, `preRelease` still applies to all exposed prerelease-capable targets, including
`v2rayN.WebAPI`; the response's legacy `preRelease` flag reflects the Web target's preference.

## Build and test the Backend

Requires the .NET 10 SDK, Node.js 22 with npm, and Python 3. Native publishing includes the
matching platform's complete Core/data bundle by default. It reuses a complete `bin` directory
marked for the current RID, then checks the WSL user cache at
`$XDG_CACHE_HOME/v2rayN/core-bundles` (or `$HOME/.cache/v2rayN/core-bundles`) before downloading.
Python 3 extracts the cached archive; `curl` is needed only on a cache miss or when refreshing.
Set `V2RAYN_REFRESH_CORE_BUNDLE=true` to fetch and cache a fresh bundle,
`V2RAYN_CORE_BUNDLE_CACHE=false` to disable the cache, or
`V2RAYN_SKIP_CORE_BUNDLE=true` to intentionally publish without Core files.

From the repository directory `v2rayN/v2rayN.WebAPI`, run:

```sh
bash Scripts/publish-native.sh linux-x64   # also linux-arm64; riscv64/loongarch64 are manual-only
bash Scripts/verify.sh
```

The publish target runs `npm ci` and `npm run build` for `v2rayN-WebUI`, then copies its `dist/`
files into the publish directory's `wwwroot/`. The native publish script also adds the matching
Core/data bundle unless `V2RAYN_SKIP_CORE_BUNDLE=true` is set.

To create local Linux x64 install and API/WebUI update ZIPs, run from this WebAPI directory:

```sh
python3 Scripts/web-release-assets.py package \
  --rid linux-x64 --publish publish/linux-x64 --dist publish/dist
```

This creates `publish/dist/v2rayN-linux-64-WebAPI.zip` (full install) and
`publish/dist/v2rayN-linux-64-WebAPI-update.zip` (API/WebUI update). The full-install ZIP includes
the compiled UI under `wwwroot/`, the Core/data bundle, and `.env.example`. The update ZIP carries
the API executable, build identity, and bundled `wwwroot/` static files, but excludes Core files,
user data, and credentials. Deployments with a separate WebUI directory continue to manage those
static files through their existing deployment workflow; API self-update only replaces the API.

To install and run the full Linux package:

```sh
mkdir -p "$HOME/v2rayn-web"
unzip publish/dist/v2rayN-linux-64-WebAPI.zip -d "$HOME/v2rayn-web"
cd "$HOME/v2rayn-web"
cp .env.example .env
chmod 600 .env
# Optional for local passwordless sign-in: set V2RAYN_WEB_LOCAL_AUTH_BYPASS=true in .env.
./v2rayN.WebAPI --foreground
```

Then open `http://127.0.0.1:5080/`. The CI workflow also builds full-install ZIPs for Windows
x64/ARM64; use those packages for a complete Windows installation with the matching Core/data
bundle.

`Scripts/verify.sh` builds and tests the Backend, runs ServiceLib tests, checks startup/security,
and exercises API ZIP/self-update package boundaries and real different-layout Linux update,
rollback and invalid-executable rejection. Integration tests live under `Tests/Integration/`
(security defaults, release packaging dry-run, full-ZIP runtime, native update regression, and
the Windows smoke: `Test-Windows.ps1 -Mode startup|update`). The independent `build-WebAPI.yml`
workflow runs these checks, Windows x64/ARM64 build/startup smoke (the self-update
replacement/rollback smoke stays on win-x64), native Linux builds, and Linux container builds on
relevant PRs and pushes to `master`; it can also be dispatched manually or called by a release
workflow. Releases include Linux x64/ARM64 and Windows x64/ARM64 packages;
Linux containers are built for amd64 and arm64.

`Tests/Integration/test-native-update-identity.py <previous-publish-dir> <candidate-publish-dir>`
additionally exercises real native helper replacement and health-mismatch rollback with two
distinct versions, isolated data/ports and preserved unrelated file/Core markers. It never uses
user configuration.

### Native self-update and legacy helpers

The update worker runs from a GUID-named copy of the current executable beside the installation
(owner-only permissions on Linux). This keeps its single-file bundle path unchanged during
replacement and rollback: .NET loads dependencies lazily, and replacing a running helper's own
executable with a different bundle layout can break later assembly loads. On Linux the outer
helper waits for the worker, propagates its result, and removes the copy; on Windows the detached
helper waits for the prior process and schedules its own copy for deletion after exit. Configuration
and data paths remain unchanged.

`Tests/Integration/test-native-update-regression.sh <native-publish-directory>` deliberately
changes the candidate's bundle layout with test-only assembly metadata; version-only fixtures can
conceal this failure. It checks actual replacement, rollback, invalid-executable rejection and
worker cleanup, and is included in `Scripts/verify.sh`.

**Installations using the previous WebAPI updater need one manual upgrade.** That updater cannot
install the API/WebUI package because it contains `wwwroot/`; Linux builds predating helper
isolation cannot acquire that fix through self-update either. Stop the instance, back up the
executable, build identity, data, and `.env`, then replace the application files with the new
full-install package and restore retained data. If an older self-update failed, keep its application
backup until the restored version is healthy. The new updater replaces the API and bundled WebUI in
one transaction. Deployments with a separate WebUI directory manage those files through their
existing workflow; container deployments continue to redeploy the whole container.

## Product identity and update migration

The directory, project file, namespace, assembly/executable, embedded resource names, build
identity file/product and updater target are now `v2rayN.WebAPI`. Launcher/update helpers,
native/package scripts, Containerfile, solution registration, CI and tests use that identity.
The lock is `v2rayN.WebAPI.instance.lock`; the build identity is `v2rayN.WebAPI.build.json`;
health headers are `X-v2rayn-WebAPI-*`; the update capability is `WebAPI.self-update`; update
progress/runtime-state files are `WebAPI-update-progress.json` and
`WebAPI-update-runtime-state.json`; the main workflows are `build-WebAPI.yml` and
`release.yml`, with `update-root-certificates.yml` maintaining the embedded root CA bundles.

**Old experimental `v2rayN.Web` installs require a one-time manual reinstall.** Stop the old
instance first (including its systemd/container supervisor), back up data and `.env`, install
the new full package, update ExecStart/container entrypoint, and restore the retained data.
Do not run the two executables against the same data directory. There is no cross-name update
helper, executable alias or silent in-place migration. Old-product manifests/packages are not
accepted by the new updater; new `WebAPI → WebAPI` updates preserve the transactional helper,
health/PID/lock checks, atomic replacement/rollback and executable/Core/data boundaries.
Package staging checks Linux ELF64 headers/program tables (x86-64, AArch64, RISC-V, LoongArch) or
Windows PE32+ headers (AMD64, ARM64) against the declared RID before replacement; a script,
truncated image, or wrong-architecture candidate cannot reach shutdown/swap merely by carrying
the correct JSON identity.

API-owned `SelectedCoreTypes` and `CheckPreReleaseCoreTypes` entries `v2rayN.Web` are normalized
to `v2rayN.WebAPI` at startup; legacy settings payloads are also normalized. Desktop/Core/hidden
preferences are preserved. This migrates preferences, not the executable or package identity.

Intentional compatibility names remain: `V2RAYN_WEB_*` configuration (including the Management
Key and allowed-origin variables), `WebVersion`/`WebCommit`/`WebBuildDate`/`WebRepository` build metadata,
`webVersion` and related status fields, the `/api/web-updates` routes, generic Web host/security
class names, existing systemd unit / install-path examples, and the legacy `guiConfigs/web-auth.json`
location that `WebAuthStorage` migrates to `WebAPIData/WebAPI-auth.json`. These are not stale
executable assumptions.

## Uninstall

The release is a ZIP deployment and has no built-in uninstaller. Stop WebAPI and any Core process it
started first. On Windows, press Ctrl+C in the window that launched the app. If you registered an
external Windows service or scheduled task, stop and remove it through its management tool. On Linux,
stop a terminal-launched instance with `./v2rayN.WebAPI --stop` from the same data directory; for a
systemd deployment, stop and disable the service unit you installed. Stop and remove container
deployments through their Compose/container manager.

After stopping the service, delete the extracted installation directory. By default, configuration,
Cores, logs, backups and `.env` are stored in or beside that directory. If the install directory was
not writable and the app switched to a per-user data directory, Windows uses `%LOCALAPPDATA%\v2rayN`;
check and remove it too if you want to erase application data. Back up any configuration you want to
keep before deletion. Removing a container does not automatically remove a separate data volume;
delete that volume separately only when its contents are no longer needed. Remove any external service
unit, scheduled task, shortcut and downloaded ZIP separately.

### Uninstalling older WebAPI builds or migrating from v2rayN.Web

Older `v2rayN.WebAPI` builds use the same uninstall process: stop the process or its external service,
then remove the corresponding install directory. If you want to keep settings, back up `.env` and the
data directory first; do not delete data you plan to migrate. In particular, Linux installs that
predate helper isolation must be stopped and manually replaced with the new full package. Their old
self-updater cannot perform this one-time upgrade. Remove the old application backup only after the
new instance starts and passes its health check.

The pre-rename experimental `v2rayN.Web` requires a separate migration and cannot be upgraded by the
WebAPI self-updater. Stop the old program and its systemd service or container, then back up its data
and `.env`. To uninstall only, remove its install directory and any service/container you created;
remove its data directory too if you no longer need it. To migrate to `v2rayN.WebAPI`, install the new
full package, update the systemd `ExecStart` or container entrypoint, and restore the data and `.env`
you want to keep. Never run both executables against the same data directory. Delete the old directory
and backups after migration is complete.

## Releases and containers

WebAPI releases use the single `.github/workflows/release.yml` workflow. To publish manually, run
`Release v2rayN.WebAPI` from `master` in Actions and enter the version. After the build and checks
pass, the workflow creates the tag at the verified commit and publishes the assets. Pushing a
version tag also starts the same release pipeline automatically. Use `MAJOR.MINOR.PATCH` with an
optional `-prerelease` suffix and no leading `v` or `+build` metadata, for example `8.0.3` or
`8.0.3-beta.2`. Tags must point to commits already merged into `master`.

Signing is optional. When `GPG_PRIVATE_KEY` is configured, the release workflow signs the assets
and uploads detached `.sig` files plus the matching public key. Without that secret, it publishes
unsigned assets. WebAPI artifact names are RID-based. CI builds Linux x64/ARM64 and Windows
x64/ARM64. RISC-V and LoongArch packaging metadata remains available for manual or out-of-band
package creation. Windows x64/ARM64 have full-install and API/WebUI update ZIPs; Windows containers
are not built.

The API release provides architecture-specific full-install and API/WebUI update ZIPs plus
`WebAPI-update.json`:

- `v2rayN-linux-64-WebAPI.zip` / `v2rayN-linux-arm64-WebAPI.zip` - API, runtime files,
  `.env.example`, and Core bundle.
- `v2rayN-linux-64-WebAPI-update.zip` / `v2rayN-linux-arm64-WebAPI-update.zip` - API executable,
  build identity, and bundled WebUI static files; user data, Core files, and credentials are
  excluded.
- `v2rayN-windows-64-WebAPI.zip` / `v2rayN-windows-arm64-WebAPI.zip` — Windows API, runtime/Core
  files, and `.env.example`.
- `v2rayN-windows-64-WebAPI-update.zip` / `v2rayN-windows-arm64-WebAPI-update.zip` — Windows API
  executable, build identity, and bundled WebUI static files; user data, Core files, and credentials
  are excluded.
- `WebAPI-update.json` — version, commit, the shared WebUI fingerprint, per-RID asset names, sizes,
  and SHA-256 digests. A RID
  entry a build does not recognize is ignored instead of rejecting the manifest.

For Docker/Podman, the included `Containerfile` builds only the API and Core runtime. Its temporary
`core-assets` build stage installs Python 3 to unpack the Core bundle; Python is not included in the
final runtime image. The Compose example requires a non-empty Management Key.

See [`FEATURE-MAP.md`](FEATURE-MAP.md) for the current ServiceLib/API feature boundary.
