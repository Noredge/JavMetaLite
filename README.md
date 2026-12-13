# JavMetaLite

<img src="windows/JavMetaLite.App/Resources/Brand/JavMetaLite-64.png" width="64" alt="JavMetaLite icon">

[简体中文](README.zh-Hans.md) · [繁體中文](README.zh-Hant.md) · **English** · [日本語](README.ja.md)

[![Windows CI](https://github.com/Noredge/JavMetaLite/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Noredge/JavMetaLite/actions/workflows/ci.yml)
[![macOS CI](https://github.com/Noredge/JavMetaLite/actions/workflows/macos.yml/badge.svg?branch=main)](https://github.com/Noredge/JavMetaLite/actions/workflows/macos.yml)

Review movie details and artwork side by side, then save Jellyfin-compatible NFO files, posters and stills. JavMetaLite runs on Windows and macOS and works with a single video or a queue of movies.

## Download

| Platform | Requirements | Download |
| --- | --- | --- |
| Windows **1.4.0** | Windows 10/11 x64 | [Portable ZIP](https://github.com/Noredge/JavMetaLite/releases/download/v1.4.0/JavMetaLite-v1.4.0-win-x64-portable.zip) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/v1.4.0) |
| macOS **1.2.0** | Apple Silicon · macOS 15+ | [App ZIP](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip) · [SHA-256](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip.sha256) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.2.0) |

Run `shasum -a 256 -c JavMetaLite-macOS-arm64-Release-adhoc.zip.sha256` in the folder containing the Mac ZIP and checksum.

Windows uses WebView2 for its embedded browser. The macOS package is ad-hoc signed and has not been notarized. See the [first-launch guide](macos/README.md#first-launch). Intel Macs are untested.

## Screenshots

![Queue, cover art and movie details in Windows 1.4.0](docs/images/windows-1.4.0-workspace.en.png)<br>
<sub>Windows 1.4.0</sub>

![Movie queue, local artwork and save settings in the macOS workbench](docs/images/macos-1.2.0-workspace.en.png)<br>
<sub>macOS 1.2.0</sub> · [What’s new in 1.2.0](CHANGELOG.md#macos-120)

Save previews and results start with one collapsed row per movie. Open a row to check file changes or reveal a saved file in Finder.

[More screenshots](docs/SCREENSHOTS.md) · Synthetic demo data.

## Features

- Add movies or scan folders; group CD1/CD2 parts and review movies in a batch queue.
- Search with LibreDMM (recommended default), R18.dev or custom multi-source rules. JAVLibrary is manual web lookup only.
- Edit local NFO metadata, choose artwork sources and stills, and export NFO, poster, fanart and optional stills (`extrafanart`).
- Read `movie.nfo` and folder-level artwork in dedicated movie folders; retain their names when saving in place.
- Look up a catalog number directly, or drop a movie to review its local data before searching online.
- Preview file changes before saving; keep movies in place or organize them into a chosen folder. Four UI languages supported.

## Build from source

Install Git and the exact .NET SDK in [global.json](global.json), then clone this repository. Run these commands from its root:

**Windows (PowerShell)**

```powershell
dotnet build .\windows\JavMetaLite.App\JavMetaLite.App.csproj -c Release
.\scripts\New-ReleasePackage.ps1
.\scripts\Test-PortablePackage.ps1
```

**macOS (Xcode or Command Line Tools with macOS 15+ SDK)**

```sh
./scripts/macos/package.sh --arch arm64 --configuration Release --sign-mode adhoc
./scripts/macos/test.sh --arch arm64 --configuration Release
```

Builds restore NuGet packages on first use. Outputs: `release/` (Windows), `artifacts/macos/` (macOS). [Windows](windows/README.md) · [macOS](macos/README.md)

## Repository

| Directory | Purpose |
| --- | --- |
| [windows/](windows/README.md) | Windows application and tests |
| [macos/](macos/README.md) | Native macOS application, Worker and tests |
| [shared/](shared/README.md) | Shared Core, portable imaging and tests |
| [docs/](docs/README.md) | Current guides, technical docs and historical records |
| [scripts/](scripts/README.md) | Build, test and release tools |

[Documentation](docs/README.md) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
