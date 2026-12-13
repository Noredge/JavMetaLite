# Documentation

Use the platform guides to install a published build or compile the current source. The [screenshot gallery](SCREENSHOTS.md) identifies the build shown for each platform.

## Using and building

| Platform | Guide | Tests | Release information |
| --- | --- | --- | --- |
| Windows | [Installation and build](../windows/README.md) | [Development and testing](windows/TESTING.md) | [Published release](https://github.com/Noredge/JavMetaLite/releases/latest) |
| macOS | [Installation and build](../macos/README.md) · [Bundled first-launch guide](macos/PACKAGE.md) | [Core/full and manual checks](macos/TESTING.md) | [Current verification limits](macos/STATUS.md) · [Published release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.2.0) |

## Maintained technical documents

- [Repository layout](maintainer/REPOSITORY.md) · [Script inventory](../scripts/README.md) · [Maintenance workflow](maintainer/MAINTENANCE.zh-Hans.md)
- [Shared Core and imaging](../shared/README.md)
- macOS: [Architecture](macos/ARCHITECTURE.md) · [Worker protocol](macos/PROTOCOL.md) · [Protocol contract and fixtures](../contracts/worker-v1/README.md)
- Safety: [Requirements](macos/SAFETY-MATRIX.md) · [Cross-platform regression requirements](macos/WINDOWS-CASE-REGRESSION.md)
- macOS releases: [Procedure](macos/RELEASING.md) · [Checklist](macos/RELEASE-CHECKLIST.md)
- Licensing: [Project license](../LICENSE) · [Shared/Windows notices](../THIRD_PARTY_NOTICES.md) · [macOS notices](macos/THIRD_PARTY_NOTICES.md)

## Historical records

[Earlier releases, screenshots and measurements](archive/README.md) · [Changelog](../CHANGELOG.md)

Keep current requirements in the relevant guide and synthetic inputs in `fixtures/`. Store local test reports under the ignored `artifacts/` directory. Packaged licenses and first-launch instructions must stay at the paths used by release tooling.
