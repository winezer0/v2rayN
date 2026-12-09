# v2rayN.WebAPI

`v2rayN.WebAPI` is an ASP.NET Core service for managing the v2rayN runtime. It bundles the existing `v2rayN-WebUI` frontend and serves it from the same origin as its API. It is the product maintained in this repository.

## Documentation

See the [WebAPI guide](v2rayN/v2rayN.WebAPI/README.md) for configuration, authentication, deployment, supported operations, and update behavior.

## Build and test

Build and test instructions are in the [WebAPI guide](v2rayN/v2rayN.WebAPI/README.md#build-and-test-the-backend). The API depends on the shared `ServiceLib` project.

## Releases

WebAPI release packages and update manifests are built by [release-WebAPI.yml](.github/workflows/release-WebAPI.yml) and published with GPG signatures. See the [release documentation](v2rayN/v2rayN.WebAPI/README.md#releases-and-containers).

## Community

- Telegram group: https://t.me/v2rayN
- Telegram channel: https://t.me/github_2dust
