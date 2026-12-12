# v2rayN

[简体中文](readme.md) | [English](readme.en.md)

This repository maintains `v2rayN.WebAPI`, an ASP.NET Core service for managing the v2rayN runtime, together with the `v2rayN-WebUI` frontend served from the same origin as its API.

## Documentation

See the [WebAPI guide](v2rayN/v2rayN.WebAPI/readme.en.md) for configuration, authentication, deployment, supported operations, updates, uninstallation and legacy migration.

## Build and test

Build and test instructions are in the [WebAPI guide](v2rayN/v2rayN.WebAPI/readme.en.md#build-and-test-the-backend). The API depends on the shared `ServiceLib` project.

## Releases

WebAPI release packages and update manifests are built by [release.yml](.github/workflows/release.yml) and published to GitHub Releases. Enter a version to publish manually or push a matching version tag for automatic publishing. Detached GPG signatures are added when the `GPG_PRIVATE_KEY` secret is configured; otherwise the assets are published unsigned. See the [release documentation](v2rayN/v2rayN.WebAPI/readme.en.md#releases-and-containers).

## Community

- Telegram group: https://t.me/v2rayN
- Telegram channel: https://t.me/github_2dust
