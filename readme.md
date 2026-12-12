# v2rayN

[简体中文](readme.md) | [English](readme.en.md)

本仓库维护 `v2rayN.WebAPI`（基于 ASP.NET Core 的 v2rayN 运行管理服务），以及与 API 同源提供的 `v2rayN-WebUI` 前端。

## 文档

配置、认证、部署、支持的功能、更新、卸载与旧版迁移请参阅 [WebAPI 指南](v2rayN/v2rayN.WebAPI/readme.md)。

## 构建与测试

构建和测试方法见 [WebAPI 指南](v2rayN/v2rayN.WebAPI/readme.md#构建和测试后端)。API 依赖共享的 `ServiceLib` 项目。

## 发布

WebAPI 发布包和更新清单由 [release.yml](.github/workflows/release.yml) 构建并发布到 GitHub Releases。可手动输入版本号发布，也可推送符合版本格式的 tag 自动发布。配置仓库 Secret `GPG_PRIVATE_KEY` 时会附加 GPG 分离签名；未配置时照常发布未签名资产。更多信息见 [发布与容器](v2rayN/v2rayN.WebAPI/readme.md#发布与容器)。

## 社区

- Telegram 群组：https://t.me/v2rayN
- Telegram 频道：https://t.me/github_2dust
