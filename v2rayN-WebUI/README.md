# v2rayN WebUI

The WebUI is served from the same browser origin as the v2rayN WebAPI. The standard deployment
runs one service at `http://127.0.0.1:5080/` and serves its API under `/api/*`. The browser has no
Backend address selector, saved host history, or cross-origin API mode.

The Backend is `v2rayN.WebAPI` in [winezer0/v2rayN](https://github.com/winezer0/v2rayN).
The WebUI keeps its own package version; the standard release from this repository bundles it with
the Backend.

The UI and API may also run as separate processes or on separate machines when a reverse proxy
serves both through one origin: static UI paths go to the WebUI and `/api/*` goes to the WebAPI.
The browser always sends relative `/api` requests to that shared origin. A proxied deployment that
does not meet the direct-loopback checks must configure a Management Key before use; local
passwordless sign-in is reserved for direct loopback access.

## Development

Requirements: Node.js 22 or later and npm.

```sh
npm ci
npm test
npm run typecheck
npm run build
```

The Vite development server binds only to `127.0.0.1` and proxies `/api` to a loopback WebAPI.
The default target is `http://127.0.0.1:5080`; override it for a different local API port:

```sh
VITE_API_TARGET=http://127.0.0.1:5080 npm run dev
```

`VITE_API_TARGET` accepts loopback addresses only. Its proxy rewrites the upstream Host and Origin
for same-origin development checks and must remain local to the machine.

Refresh the README desktop/mobile screenshots with isolated fixture data (no live Backend):

```sh
PLAYWRIGHT_BROWSERS_PATH=.playwright-browsers npx playwright install chromium
npm run screenshots
```

## Single-origin deployment

For the single-machine install, publish `v2rayN.WebAPI` with its generated `wwwroot` files. One
service then serves both the UI and API, and Node.js is not needed at runtime. Set
`V2RAYN_WEB_LOCAL_AUTH_BYPASS=true` to enable automatic sign-in for direct loopback browser access.
The setting defaults to `false`. A passwordless session can be issued only for a same-origin browser
request whose TCP peer is `127.0.0.1`, whose Host/Origin pass same-origin checks, and which contains no
forwarding headers. The issued token is an ordinary API session; protected requests still need that
token and follow the existing API authorization rules without an extra source restriction.

For a separated deployment, configure the reverse proxy to serve `/` and the UI assets from the
WebUI while forwarding `/api/*` to the WebAPI without changing the browser-visible origin. The
browser does not connect to the API host directly. If the proxy uses a non-loopback Host or adds
forwarding headers, configure `V2RAYN_WEB_API_KEY` on the WebAPI and use Management Key login.
Non-loopback, container, and supervised deployments keep their existing Management Key
requirements.

To add a browser 401 prompt, set `BASIC_AUTH_ENABLE=true` and configure `BASIC_AUTH_USERNAME` and
`BASIC_AUTH_PASSWORD`. This gate applies to local and remote access; Basic authentication is off by
default and does not replace the WebUI Management Key. With Basic Auth disabled, local passwordless
sign-in can be used without the Basic prompt. See the [WebAPI authentication guide](../v2rayN/v2rayN.WebAPI/readme.en.md#authentication).

The WebUI never stores a Management Key. On upgrade, it removes legacy saved Backend addresses,
address history, unscoped tokens, and session tokens belonging to other origins; it retains only a
session scoped to the current page origin.

## Build and install

```sh
npm run build
```

The deployable static artifact is `dist/`. If it is hosted separately, the reverse proxy must
serve the static files and route `/api/*` through the same browser origin:

```sh
mkdir -p /opt/v2rayn-webui
cp -a dist/. /opt/v2rayn-webui/
```

The WebAPI release produced from this repository bundles these files under `wwwroot`; full-install
packages therefore need no separate frontend server. The app-only update ZIP contains only the
API executable and build identity, so it does not include or replace the frontend. A standalone
static host without a same-origin `/api` proxy is unsupported.

## Browser acceptance

`Tests/browser/singleMachineAuth.mjs` launches an isolated published WebAPI and a real Chromium
browser. It checks the local and remote Basic 401 gate, same-origin UI/API delivery, legacy host-setting
cleanup, local passwordless sign-in, the separate session header, one-field Management Key setup,
disconnect/reconnect behavior, REST, SSE, and the connection-page health check. Set
`WEBAPI_EXECUTABLE` to the published executable and `PLAYWRIGHT_BROWSERS_PATH` or
`CHROME_EXECUTABLE` when needed. Basic Auth is enabled by default in this check; set
`SINGLE_MACHINE_BASIC_AUTH=false` to verify the no-Basic local sign-in path.

## API compatibility

This WebUI requires a compatible `v2rayN.WebAPI` (or historical `v2rayN.Web`) API that provides
the API capabilities `auth.sessions`, `events.sse`, `editor.options`, `profiles`,
`subscriptions`, `routing`, `dns`, `settings`, `backup.restore`, `core.runtime`, `core.updates`,
and `web.self-update`.

After authentication, `GET /api/status` returns `webVersion`, `gitCommit`, `runtimeIdentifier`,
and `capabilities`. Dynamic protocol/Core/DNS/routing/editor choices come from API option
endpoints. The UI does not import or vendor ServiceLib enums, and it does not require a private
WebUI manifest or a separate API version endpoint.

`webVersion`, `web.self-update`, `/api/web-updates` and build metadata's `Web*` keys remain
intentional compatibility names. The updater consumes `/api/web-updates`' advertised `name`:
new Backends use `v2rayN.WebAPI`, while historical Backends can still use `v2rayN.Web`.

The independently versioned WebUI may not work with every historical Backend build. Pair it
with an API that reports the required capability identifiers and exposes the endpoints above.

## CI and releases

This WebUI is a subproject in the repository. GitHub Actions uses workflows under the repository
root `.github/workflows`; it does not run workflows stored under this directory. Changes to
`v2rayN-WebUI/**` trigger the root [build-WebAPI workflow](../.github/workflows/build-WebAPI.yml)
on pull requests and pushes to `master`. That workflow verifies the Backend and builds the WebUI
as part of the bundled WebAPI package. This repository does not automatically publish a standalone
`v2rayN-WebUI.zip`; normal releases are the combined WebAPI packages described in the
  [WebAPI release guide](../v2rayN/v2rayN.WebAPI/readme.en.md#releases-and-containers).

For a separate static deployment, run `npm run build` and publish `dist/` behind a same-origin
reverse proxy as described in [Build and install](#build-and-install). The WebUI's package version
and changelog remain maintained independently of the WebAPI version.

## Screenshots

<!-- Screenshots are stored in docs/screenshots and are captured from this repository's build. -->

### Desktop

![v2rayN WebUI desktop view](docs/screenshots/desktop.png)

### Mobile

![v2rayN WebUI mobile view](docs/screenshots/mobile.png)

## License

This project follows the v2rayN repository's GPL-3.0-or-later license. See [LICENSE](LICENSE).

The icon/image assets `Public/NotifyIcon1.ico`, `Public/NotifyIcon2.ico` and
`Public/v2rayN.png` are reused from [v2rayN](https://github.com/2dust/v2rayN). Their original
authors retain copyright; this WebUI does not claim original authorship.
