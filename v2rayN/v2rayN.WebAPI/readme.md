# v2rayN.WebAPI

[简体中文](readme.md) | [English](readme.en.md)

`v2rayN.WebAPI` 是运行 v2rayN 现有 `ServiceLib` 的无桌面 ASP.NET Core 服务，提供 REST API、经过认证的 SSE/运行事件、初始化与会话、设置、配置档和订阅、路由与 DNS、备份、更新，以及现有 Core 运行时桥接。服务可以在没有浏览器或桌面会话的环境中运行。运行时不依赖 Vue、React、Vite、Node.js、npm 或前端清单。

发布时也会使用 Node.js 22 构建现有 `v2rayN-WebUI` 项目，并将静态文件与 API 一起打包。WebAPI 在 `/` 提供界面，在同源下提供 `/api`；内置界面不需要单独的 WebUI 服务或 CORS 配置。管理操作需要会话：同源回环浏览器可选择启用本机免密会话，其他客户端使用 Management Key 登录。

## 启动 API

Linux x64 和 ARM64 的原生安装包及自更新包要求 **glibc 2.39 或更高版本**。

原生安装时，解压 API 完整发布包，并在安装目录启动程序：

```sh
cp .env.example .env
chmod 600 .env
# 受服务管理、容器或远程部署时，在 .env 中设置 V2RAYN_WEB_API_KEY。
./v2rayN.WebAPI --foreground
```

API 不会自动打开浏览器。在 Linux 终端中不带参数启动时，程序会脱离终端在后台运行并显示健康检查地址。`--foreground` 在前台运行，可用 Ctrl+C 安全停止；`--stop` 停止使用同一数据目录运行的实例；`--help` 显示所有选项和常用环境变量。脱离终端的子进程及后续辅助进程会保留启动上下文，因此终端启动的实例不会被误判为 systemd 服务（systemd 会向子进程传递 `INVOCATION_ID` / `JOURNAL_STREAM`）。

默认监听地址为 `http://127.0.0.1:5080`。单机部署可设置 `V2RAYN_WEB_LOCAL_AUTH_BYPASS=true`，让同源 WebUI 在本机申请普通 API 会话。该设置默认是 `false`；开启后，所有生效的监听地址都会自动改绑到 `127.0.0.1`，保留配置的端口、HTTP/HTTPS 协议和证书设置；无法安全解析的监听配置会导致启动失败。关闭时仍需像以往一样通过回环 WebUI 完成首次 Management Key 设置。只有所有监听地址都是回环地址（`127.0.0.1`、`localhost` 或 `[::1]`）时，原生本机安装才可以不设置 `V2RAYN_WEB_API_KEY`。

需要直接通过 HTTPS 访问时，可将监听地址配置为 `https://0.0.0.0:5443`，或配置 `Kestrel:Endpoints` 的 HTTPS 端点。若生效的 HTTPS 端点没有指定证书，WebAPI 首次启动会自动生成自签名证书，保存在安装数据目录 `WebAPIData/webapi-https.pfx`；Linux 上目录和私钥文件权限分别限制为 `0700` 和 `0600`。证书会跨重启、自更新和恢复保留，更新不会额外开启 HTTP 端口。浏览器会提示该自签名证书不受信任；如需消除提示，可在客户端信任该证书或配置自己的证书。配置自有 PFX 的示例：

```dotenv
V2RAYN_WEB_API_KEY=replace-with-a-long-random-management-key
Kestrel__Endpoints__Https__Url=https://0.0.0.0:5443
Kestrel__Endpoints__Https__Certificate__Path=/path/to/webapi.pfx
Kestrel__Endpoints__Https__Certificate__Password=replace-with-certificate-password
```

后台启动、停止、自更新和恢复会通过 HTTPS 使用同一证书身份探测本机实例；这些生命周期操作不要求额外配置 HTTP 健康端口。非回环监听仍必须设置 `V2RAYN_WEB_API_KEY`。

Windows 部署时，解压完整安装包，在目录中复制 `.env.example` 为 `.env`，然后启动程序：

```powershell
Copy-Item .env.example .env
# 如需修改默认监听地址或认证设置，请编辑 .env。
.\v2rayN.WebAPI.exe --foreground
```

打开 `http://127.0.0.1:5080/` 使用内置 WebUI。默认配置合适时，`.env` 文件可以省略。

LAN、NAS、无头环境、容器或 systemd 部署必须预先设置 `V2RAYN_WEB_API_KEY`。systemd 和容器部署即使只监听回环地址也必须设置。任何非回环监听地址（包括 `0.0.0.0`、`[::]`、通配符/主机名绑定及 LAN IP）若未设置该环境变量，都会导致程序拒绝启动，即使此前曾通过本机初始化保存过 Key。检查依据是最终生效的 ASP.NET Core 配置，包括 `ASPNETCORE_URLS`、命令行 `--urls`、`ASPNETCORE_HTTP_PORTS` / `ASPNETCORE_HTTPS_PORTS`（通配符绑定）和 `Kestrel:Endpoints`，并遵循其优先级。配置了多个 URL 时，只要其中一个不是回环地址就必须设置 Key；请求的 Host 请求头不会改变暴露范围。远程访问前先设置 Key，并使用 HTTPS 与防火墙/VPN 或同源反向代理保护服务；不要直接暴露到互联网。

`GET /api/health` 提供不含敏感信息的健康检查。认证后，`GET /api/status` 会返回运行中的 Backend 版本、提交号、运行时标识和能力信息。API 选项端点（包括 `/api/editor-options` 和 DNS 编辑器选项）是从 ServiceLib 派生值的权威来源；客户端应读取这些端点，而不要复制枚举或选项列表。

## 入站监听与 Mihomo 订阅

普通节点配置档按协议映射到 Xray 或 sing-box。完整的 Clash/Mihomo 订阅可以改用自定义 Core `mihomo` 导入。选择该自定义配置档会启动 Mihomo 并保留订阅中的代理组、规则和 DNS；它不使用 Xray/sing-box 路由编辑器中的规则。

入站设置分别管理基础混合 HTTP/SOCKS5 监听、可选的额外混合监听和可选的 Shadowsocks 监听。额外混合监听有独立端口，以及自己的 LAN、UDP 和认证开关。密码留空时保留已保存的凭据；设置响应只会说明是否已配置密码。基础监听也有独立的可选认证，即使启用 LAN 访问也适用。开启认证必须提供有效的用户名和密码；密码留空会保留已保存值。内部代理下载使用这些本机凭据。

新的额外混合监听默认启用认证；既有的显式关闭设置和旧监听行为会保留。两个混合监听都提供独立的随机用户名和密码按钮。随机值由浏览器加密随机数生成，只会修改尚未保存的草稿。额外混合监听端口未设置时，初始值为基础端口加一；更改基础端口不会自动更改既有额外端口，若端口冲突仍需手动修改。

每个监听都有 Share 按钮，可使用统一的地址选择器、链接预览和二维码对话框。混合监听只导出 SOCKS5 链接。需要认证且不缓存的分享端点 `POST /api/settings/inbound/mixed/{kind}/share`（`local` 或 `additional-mixed`）、`POST /api/settings/inbound/shadowsocks/share` 和 `POST /api/settings/inbound/vmess/share` 会按需使用已保存设置生成链接。对应的 `GET .../share-options` 端点会列出后端网络接口地址；NAT、容器或 WSL 后的客户端可能需要手动输入可访问的地址。
新增的 `POST /api/settings/inbound/public-ip` 端点会查询服务端公网 IPv4。

旧的 secondary-local 或 separate-LAN 设置会迁移且不改变端口。如果两者都启用，必须先选择保留哪个额外监听，Core 才能启动。

混合 HTTP/SOCKS5 监听和可选 Shadowsocks 监听也支持 Mihomo。SS 端口由用户选择，其 LAN 开关与混合监听独立：关闭时 SS 绑定 `127.0.0.1`，开启时绑定 `0.0.0.0`。SS UDP 开关控制其 UDP 套接字。启用额外混合监听的 LAN 访问不会改变基础监听的绑定地址。额外监听使用自己的认证设置；Mihomo 基础监听沿用订阅/混入配置的认证，除非显式启用本机认证。分享链接使用与托管监听相同的有效凭据。

名称为 `v2rayn-local`、`v2rayn-local-secondary`、`v2rayn-lan` 和 `v2rayn-shadowsocks` 的 Mihomo 监听由应用保留。它们会在应用订阅混入规则后重新生成，旧的顶层 `mixed-port` 会被禁用，以免出现第二个未托管的混合端口。订阅中的其他监听会保留。如果它们与受管端口/范围或顶层代理端口冲突，配置生成会被拒绝，Core 日志会指出冲突端口。SS 使用 Mihomo 普通规则和所选代理组，不会强制覆盖出站代理。明确绑定入站的订阅规则仍由订阅管理。

`GET /api/settings` 会返回 `options.shadowsocksMethodsByCore`。当前常用方法包括 `aes-128-gcm`、`aes-256-gcm`、`chacha20-ietf-poly1305`、`2022-blake3-aes-128-gcm`、`2022-blake3-aes-256-gcm` 和 `2022-blake3-chacha20-poly1305`。密码框和 Generate key 按钮组成一个输入组。密钥由浏览器加密随机数生成，只填入草稿，保存后才生效。SS2022 要求单个 Base64 编码密钥（AES-128 为 16 字节，AES-256/ChaCha20 为 32 字节）；保存、分享和 Core 启动时都会检查密钥是否匹配，包括此前保留的旧密码。设置响应会提供 `passwordCompatibleMethods`，说明已保存凭据适用于哪些方法，但不会返回密码本身。更改方法会保留草稿密钥；凭据不兼容时会显示行内错误，并阻止保存，直到用户更换或重新生成密钥。兼容的密钥会保留。

不支持的 Core 或自定义配置组合会在停止运行中的 Core 之前被拒绝。其他完整的 Xray/sing-box 自定义配置会按提供内容加载，不会自动套用受管 SS 设置。配置了 SOCKS 前置 Core 时，由它拥有受管监听。

状态 API 和设置页面会将实际运行的监听地址与端口同编辑中的设置分开展示。就绪检查要求所有受管 TCP 监听均可用；如果 SS 启用了 UDP，还要求其 UDP 套接字可用。分享操作需要认证且按需生成；普通设置读取不会返回 SS 密码。

如需单独检查 Core 互操作性，先构建 `ServiceLib.Tests`，设置 `V2RAYN_MIHOMO_TEST_FIXTURES=/tmp/v2rayn-mihomo-fixtures` 运行 `MihomoInboundTests`，再运行：

```sh
bash Tests/Integration/test-shadowsocks-inbound.sh /path/to/sing-box /path/to/xray \
  /path/to/mihomo /tmp/v2rayn-mihomo-fixtures
```

可选的 Mihomo 用例需要 Python PyYAML。测试使用生成的配置、本地 TCP/UDP 目标和显式代理，并包含 LAN 绑定检查。对于已经启用 SS 且指定 SOCKS 上游的已部署 API，还可以执行以下测试：它会导入临时 Mihomo 订阅、比较真实 SOCKS/SS 出口 IP、刷新订阅、重启 Core，再恢复原配置档。脚本从部署目录的 `.env` 读取 Management Key，不会打印凭据：

```sh
python3 Tests/Integration/test-mihomo-webapi.py /path/to/deployment
```

## 认证

- `V2RAYN_WEB_API_KEY` 是 Management Key。只在 `POST /api/auth/login` 中提交它。
- `V2RAYN_WEB_LOCAL_AUTH_BYPASS=true` 仅允许符合来源条件的请求申请 `POST /api/auth/local-session`：实际 TCP 对端必须是 IPv4 `127.0.0.1`，Host/Origin 通过同源校验，且请求不含转发头。来源校验只在签发时执行；签发后的普通会话沿用现有 `X-Session-Token` 认证和 API 授权规则，不再对后续 REST、SSE 票据或事件流请求增加来源限制。
- 设置 `BASIC_AUTH_ENABLE=true`，并配置 `BASIC_AUTH_USERNAME` 与 `BASIC_AUTH_PASSWORD`，可为 WebUI 页面和 API 请求增加外层 HTTP Basic 认证；启用后本机和远程请求都必须提供 Basic 凭据，未提供时显示原生 401 登录提示。密码没有最短长度要求。本机免密会话仍可申请，但浏览器必须先通过 Basic Auth；若希望本机免密登录不出现 Basic 提示，请关闭 Basic Auth（`BASIC_AUTH_ENABLE=false` 或不设置）。`/api/health` 和 CORS `OPTIONS` 预检仍可不带 Basic 凭据访问。
- 通过 LAN 暴露 Basic 认证时应使用 HTTPS。HTTP 本身只对 Basic 凭据进行编码，不会加密。反向代理部署应使用同源代理并保留转发头，避免代理请求被误认为直接本机请求。开启本机免密后服务会强制只监听 `127.0.0.1`，因此其他设备不能再通过 LAN 访问该服务。
- 本机免认证不会免除非回环监听、容器或受监督部署的 Management Key 启动要求，也不会关闭已启用的 Basic Auth。通过本机登录后，可在内置 WebUI 的 Security 页面设置持久 Management Key，或通过环境变量配置 `V2RAYN_WEB_API_KEY`。
- WebUI 通过 `X-Session-Token` 发送会话令牌；受保护 API 只接受此请求头。`Authorization` 专用于 HTTP Basic。旧式 `Authorization: Bearer` 会话请求会被拒绝。API 客户端必须把会话令牌放在 `X-Session-Token`；开启 Basic 认证时，还要在 `Authorization` 中提供 Basic 凭据。
- Management Key 只在 `POST /api/auth/login` 中交换，它本身不是 API 会话令牌。
- `POST /api/auth/sse-ticket` 会为 `/api/events` 返回短时有效的一次性票据。
- 初始化、登录限速、会话过期/撤销、LAN/初始化策略、DNS 重绑定检查和 API 授权均由 Backend 管理，对所有客户端一致生效。
- API 不启用通配符 CORS。客户端的托管和配置彼此独立。

## 浏览器/客户端来源与严格 CORS

独立托管的浏览器客户端可以直接连接 API：

```ini
V2RAYN_WEB_API_KEY=<your-management-key>
V2RAYN_WEB_ALLOWED_ORIGINS=https://client.example.com,https://another.example.com
```

未设置或为空的来源列表会拒绝跨源 API 请求。条目必须是精确的 HTTP(S) 来源（协议、主机和端口）；路径、查询参数、片段、凭据、空列表项和通配主机都会在启动时被拒绝。默认端口会规范化。`https://good.example.com.evil.com` 不匹配 `https://good.example.com`。判断来源时不使用转发头。

来源守卫会在限速、会话授权、SSE 票据消费或任何修改操作之前拒绝不允许的 `Origin` 请求。没有 Origin 的原生客户端和同源客户端保持原有行为，访问受保护端点仍需 `X-Session-Token`。允许来源的 OPTIONS 预检会在会话授权前完成。CORS 支持 GET、HEAD、POST、PUT、DELETE 和 OPTIONS，允许 `Authorization`、`X-Session-Token`、`Content-Type`，仅暴露下载用的 `Content-Disposition`。它不会启用凭据、Cookie、通配来源或对私有网络预检的一概放行。SSE 票据和 `/api/events` 也遵循相同策略。来源白名单只授予浏览器访问能力，不代表身份认证；只允许可信来源。

TLS/路径前缀反向代理后的同源浏览器，即使 Kestrel 看到的是内部 HTTP URL，也可通过浏览器控制的 `Sec-Fetch-Site: same-origin` 保持 REST 访问。该规则不会开放 CORS 响应头、初始化权限或内部健康诊断。同站/跨站浏览器请求仍要求精确允许来源。原生客户端不能通过伪造此请求头获得权限：它们本来就可以不带 Origin 请求，但仍需通过相同的 Management Key/会话认证。

首次设置 Management Key 仍要求**直接回环连接 + localhost/回环 Host + 无转发头**，并且还要求同源请求（或无 Origin 的原生请求）。允许的 CORS 来源不能初始化 Management Key。`/api/setup/status` 保持公开，并报告本次请求可用的本机认证和初始化权限。LAN/远程/受监督部署必须在启动前配置 `V2RAYN_WEB_API_KEY`。本机免认证不适用于独立/跨源托管的 WebUI 客户端。

通过 HTTPS 公共仪表盘连接 HTTP localhost/LAN 时，仍受浏览器本地网络访问权限和混合内容限制。CORS 无法绕过这些限制；请在目标浏览器验证 REST 和原生 EventSource。某些浏览器即使获得权限也会阻止 HTTP LAN 访问，应改用 HTTPS API 或同源反向代理。不要通过暴露未认证/通配监听，或关闭现有监听器/Management Key 策略来规避浏览器限制。

发布目录 `wwwroot` 包含内置 UI 时，非 API 路径会提供静态文件，访问 `/` 会打开 WebUI。未包含 WebUI 资源的构建访问 `/` 会返回 404。启动器显示其启动实例的 API 健康检查地址，不会打开浏览器或客户端应用。发布包包含已编译的 UI，运行中的服务不需要 Node.js，也不需要单独的前端安装目录。

## 预发布更新偏好

更新检查与安装默认采用 `CheckPreReleaseCoreTypes` 中各目标自己的设置；API 自更新目标为 `v2rayN.WebAPI`，独立于 Desktop 的 `v2rayN` 和 Core 更新目标。列表或条目缺失时默认只检查稳定版。显式传入 `preRelease=true` 或 `false` 只覆盖本次请求；批量操作按各目标自身偏好执行。

`GET /api/core-updates` 返回 `checkPreReleaseCoreTypes`。将该列表传给 `PUT /api/core-updates/settings` 可保存独立偏好（空列表表示全部关闭）。未由此更新器提供的目标会保留已保存的偏好。旧客户端省略列表时，`preRelease` 仍会应用于所有可检查预发布版本的目标，包括 `v2rayN.WebAPI`；响应中旧版 `preRelease` 字段反映 Web 目标的偏好。

## 构建和测试后端

需要 .NET 10 SDK、Node.js 22 与 npm，以及 Python 3。原生发布默认包含对应平台的完整 Core/数据包。脚本会复用带有当前 RID 标记的完整 `bin` 目录，否则会先检查 WSL 用户缓存 `$XDG_CACHE_HOME/v2rayN/core-bundles`（或 `$HOME/.cache/v2rayN/core-bundles`），再下载。Python 3 用于解压缓存；仅缓存未命中或显式刷新时才需要 `curl`。设置 `V2RAYN_REFRESH_CORE_BUNDLE=true` 可重新获取并缓存；设置 `V2RAYN_CORE_BUNDLE_CACHE=false` 可禁用缓存；设置 `V2RAYN_SKIP_CORE_BUNDLE=true` 可有意在不含 Core 文件的情况下发布。

在仓库目录 `v2rayN/v2rayN.WebAPI` 中运行：

```sh
bash Scripts/publish-native.sh linux-x64   # 也支持 linux-arm64；riscv64/loongarch64 仅手工打包
bash Scripts/verify.sh
```

发布目标会对 `v2rayN-WebUI` 执行 `npm ci` 和 `npm run build`，再把 `dist/` 文件复制到发布目录的 `wwwroot/`。原生发布脚本也会加入对应平台的 Core/数据包，除非设置 `V2RAYN_SKIP_CORE_BUNDLE=true`。

要在本机生成 Linux x64 完整安装包和 API/WebUI 更新包，在此 WebAPI 目录中运行：

```sh
python3 Scripts/web-release-assets.py package \
  --rid linux-x64 --publish publish/linux-x64 --dist publish/dist
```

该命令会生成 `publish/dist/v2rayN-linux-64-WebAPI.zip`（完整安装包）和 `publish/dist/v2rayN-linux-64-WebAPI-update.zip`（API/WebUI 更新包）。完整包包含 `wwwroot/` 下的已编译 UI、Core/数据包和 `.env.example`。更新包包含 API 可执行文件、构建标识和内置 `wwwroot/` 静态文件，不含 Core、用户数据或凭据。使用独立 WebUI 目录的部署仍按原有流程管理静态文件；API 自更新只替换 API。

完整 Linux 包的安装与启动方式：

```sh
mkdir -p "$HOME/v2rayn-web"
unzip publish/dist/v2rayN-linux-64-WebAPI.zip -d "$HOME/v2rayn-web"
cd "$HOME/v2rayn-web"
cp .env.example .env
chmod 600 .env
# 本机免密登录可选：在 .env 中设置 V2RAYN_WEB_LOCAL_AUTH_BYPASS=true。
./v2rayN.WebAPI --foreground
```

随后打开 `http://127.0.0.1:5080/`。CI 也会构建 Windows x64/ARM64 完整安装包；这些包提供完整安装所需的匹配 Core/数据文件。

`Scripts/verify.sh` 会构建并测试 Backend，运行 ServiceLib 测试，检查启动与安全策略，并覆盖 API ZIP/自更新包边界、不同目录布局下的 Linux 更新、回滚和无效可执行文件拒绝。集成测试位于 `Tests/Integration/`，包括安全默认值、发布打包演练、完整 ZIP 运行、自更新回归和 Windows 冒烟测试（`Test-Windows.ps1 -Mode startup|update`）。独立的 `build-WebAPI.yml` 工作流会在相关 PR 和推送到 `master` 时运行这些检查、Windows x64/ARM64 构建与启动冒烟（自更新替换/回滚冒烟只在 win-x64 上运行）、原生 Linux 构建及 Linux 容器构建；它也可手动触发或由发布工作流调用。发布目标为 Linux x64/ARM64 和 Windows x64/ARM64；Linux 容器构建 amd64 和 arm64。

`Tests/Integration/test-native-update-identity.py <previous-publish-dir> <candidate-publish-dir>` 还会使用两个不同版本、隔离的数据目录/端口及保留的无关文件/Core 标记，实际验证原生辅助程序替换和健康检查不匹配时的回滚。测试不会使用用户配置。

### 原生自更新与旧版辅助程序

更新工作进程会在安装目录旁从当前可执行文件复制一个 GUID 命名的副本（Linux 上仅所有者可访问）。这样替换和回滚时，辅助程序自身的单文件捆绑路径保持不变：.NET 会延迟加载依赖，若在运行中替换辅助程序自身的可执行文件且捆绑布局不同，可能导致之后加载程序集失败。Linux 外层辅助程序会等待工作进程、传递退出结果并删除副本；Windows 分离的辅助程序会等待原进程结束，并安排自身在退出后删除。配置和数据路径保持不变。

`Tests/Integration/test-native-update-regression.sh <native-publish-directory>` 会使用仅供测试的程序集元数据故意改变候选包的捆绑布局；只按版本号构造的测试样本可能掩盖此类故障。测试会检查实际替换、回滚、无效可执行文件拒绝和工作进程清理，并包含在 `Scripts/verify.sh` 中。

**使用旧版 WebAPI 自更新器的安装需要手动升级一次。** 旧更新器不能安装包含 wwwroot/ 的 API/WebUI 更新包；Linux 上早于辅助程序隔离修复的版本也无法通过自更新获得该修复。请停止实例，备份可执行文件、构建标识、数据和 .env，再用新版完整包替换应用文件并恢复保留的数据。若旧版自更新此前失败，请保留旧应用备份，确认恢复版本健康后再清理。新更新器会在同一事务中替换 API 和内置 WebUI；独立 WebUI 目录仍按原流程管理静态文件，容器部署继续整体重新部署。

## 产品标识与更新迁移

目录、项目文件、命名空间、程序集/可执行文件、嵌入资源名、构建标识文件/产品名和更新目标现均为 `v2rayN.WebAPI`。启动/更新辅助程序、原生/打包脚本、Containerfile、解决方案注册、CI 和测试均已使用该标识。锁文件为 `v2rayN.WebAPI.instance.lock`；构建标识文件为 `v2rayN.WebAPI.build.json`；健康响应头为 `X-v2rayn-WebAPI-*`；更新能力名为 `WebAPI.self-update`；更新进度/运行时状态文件为 `WebAPI-update-progress.json` 和 `WebAPI-update-runtime-state.json`；主要工作流为 `build-WebAPI.yml` 和 `release.yml`，根 CA 维护工作流为 `update-root-certificates.yml`。

**旧的实验版 `v2rayN.Web` 安装必须手动完整重装一次。** 先停止旧实例（包括 systemd/容器监督进程），备份数据和 `.env`，安装新版完整包，更新 ExecStart/容器入口，然后恢复保留的数据。不要让两个可执行文件同时使用同一数据目录。没有跨名称更新辅助程序、可执行文件别名或静默原地迁移。新版更新器不接受旧产品的清单/安装包；新的 `WebAPI -> WebAPI` 更新会保留事务式辅助程序、健康/PID/锁检查、原子替换/回滚及可执行文件/Core/数据边界。

包暂存阶段会按声明的 RID 检查 Linux ELF64 头和程序表（x86-64、AArch64、RISC-V、LoongArch）或 Windows PE32+ 头（AMD64、ARM64），再执行替换。脚本、截断文件或错误架构的候选程序即使带有正确 JSON 标识，也无法进入停止服务/替换阶段。

API 管理的 `SelectedCoreTypes` 和 `CheckPreReleaseCoreTypes` 中 `v2rayN.Web` 条目会在启动时规范化为 `v2rayN.WebAPI`；旧客户端发送的设置也会规范化。Desktop/Core/隐藏偏好会保留。这只迁移偏好设置，不会迁移可执行文件或安装包标识。

以下名称为有意保留的兼容名称：`V2RAYN_WEB_*` 配置（包括 Management Key 和允许来源变量）、`WebVersion`/`WebCommit`/`WebBuildDate`/`WebRepository` 构建元数据、`webVersion` 等状态字段、`/api/web-updates` 路由、通用 Web 主机/安全类名、现有 systemd 单元/安装路径示例，以及 `WebAuthStorage` 会迁移到 `WebAPIData/WebAPI-auth.json` 的旧路径 `guiConfigs/web-auth.json`。这些名称并非过时的可执行文件假设。

## 卸载

发布包是 ZIP 解压部署，没有内置卸载器。卸载前先停止 WebAPI 和由它启动的 Core。Windows 可在启动程序的窗口按 Ctrl+C；若你另行注册了系统服务或计划任务，应先通过对应管理工具停止并删除它。Linux 普通终端启动的实例可从同一数据目录使用 `./v2rayN.WebAPI --stop` 停止；systemd 部署应停止并禁用自己的服务单元。容器部署应通过对应的 Compose/容器管理方式停止并移除容器。

停止服务后，删除解压出的安装目录。默认情况下，配置、Core、日志、备份和 `.env` 都在安装目录旁或其子目录中。若程序因安装目录不可写而改用用户数据目录，Windows 位置为 `%LOCALAPPDATA%\v2rayN`；完整卸载且不保留数据时，也要检查并删除该目录。删除前请先备份想保留的配置。若容器数据使用独立卷，删除容器不会自动删除卷；确认不再需要其中数据后再单独删除。由用户自行创建的服务单元、计划任务、快捷方式和下载的 ZIP 也需分别处理。

### 卸载旧版 WebAPI 或迁移旧版 v2rayN.Web

旧版 `v2rayN.WebAPI` 使用相同的卸载方式：先停止进程或其外部服务，再移除对应安装目录。若要保留配置，请先备份 `.env` 和数据目录；不要在卸载时删除需要迁移的数据。特别是 Linux 上使用 helper 隔离修复前版本的安装，需要停止旧实例并手动安装新版完整包，不能依靠旧版自更新完成这次升级。确认新版启动并健康后，再清理旧程序备份。

改名前的实验版 `v2rayN.Web` 需要单独迁移，不能通过 WebAPI 自更新覆盖。先停止旧程序及其 systemd 服务或容器；备份旧安装的数据和 `.env`。如果只想卸载，移除旧安装目录和自己创建的服务/容器，并按需删除数据目录。如果要迁移到 `v2rayN.WebAPI`，安装新版完整包、修改 systemd `ExecStart` 或容器入口，再恢复需要的数据和 `.env`。不要让新旧两个程序同时使用同一数据目录。确认迁移完成后再删除旧目录和备份。

## 发布与容器

WebAPI 发布统一由 `.github/workflows/release.yml` 处理。手动发布时，在 Actions 中选择 `Release v2rayN.WebAPI`，从 `master` 运行并输入版本号；构建与验收通过后，工作流会将 tag 建立在本次验证的提交上并发布资产。也可直接推送版本 tag 自动发布。版本使用 `MAJOR.MINOR.PATCH`，可带 `-prerelease` 后缀，例如 `8.0.3` 或 `8.0.3-beta.2`；不加 `v` 前缀或 `+build` 元数据。tag 必须指向已合入 `master` 的提交。

签名是可选项。配置 `GPG_PRIVATE_KEY` 后，同一发布流程会签名资产、上传分离的 `.sig` 文件和对应公钥；未配置时照常发布未签名资产。WebAPI 资产名按 RID 区分。CI 发布 Linux x64/ARM64 和 Windows x64/ARM64；RISC-V 与 LoongArch 的打包元数据仍可供手工或外部打包使用。Windows x64/ARM64 提供完整安装包和 API/WebUI 更新包；不构建 Windows 容器。

API 发布提供按架构区分的完整安装 ZIP、API/WebUI 更新 ZIP，以及 `WebAPI-update.json`：

- `v2rayN-linux-64-WebAPI.zip` / `v2rayN-linux-arm64-WebAPI.zip`：API、运行时文件、`.env.example` 和 Core 包。
- `v2rayN-linux-64-WebAPI-update.zip` / `v2rayN-linux-arm64-WebAPI-update.zip`：API 可执行文件、构建标识和内置 WebUI 静态文件；不含用户数据、Core 文件或凭据。
- `v2rayN-windows-64-WebAPI.zip` / `v2rayN-windows-arm64-WebAPI.zip`：Windows API、运行时/Core 文件和 `.env.example`。
- `v2rayN-windows-64-WebAPI-update.zip` / `v2rayN-windows-arm64-WebAPI-update.zip`：Windows API 可执行文件、构建标识和内置 WebUI 静态文件；不含用户数据、Core 文件或凭据。
- `WebAPI-update.json`：版本、提交号、WebUI 指纹、各 RID 的资产名、大小和 SHA-256 摘要。当前构建不认识的 RID 条目会被忽略，不会导致整个清单被拒绝。

Docker/Podman 使用随仓库提供的 `Containerfile`，它只构建 API 和 Core 运行时。临时 `core-assets` 构建阶段会安装 Python 3 以解包 Core 资源；Python 不会被打包到最终运行镜像中。Compose 示例要求设置非空 Management Key。

当前 ServiceLib/API 功能边界见 [`FEATURE-MAP.md`](FEATURE-MAP.md)。
