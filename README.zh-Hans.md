# JavMetaLite

<img src="windows/JavMetaLite.App/Resources/Brand/JavMetaLite-64.png" width="64" alt="JavMetaLite icon">

**简体中文** · [繁體中文](README.zh-Hant.md) · [English](README.md) · [日本語](README.ja.md)

[![Windows CI](https://github.com/Noredge/JavMetaLite/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Noredge/JavMetaLite/actions/workflows/ci.yml)
[![macOS CI](https://github.com/Noredge/JavMetaLite/actions/workflows/macos.yml/badge.svg?branch=main)](https://github.com/Noredge/JavMetaLite/actions/workflows/macos.yml)

JavMetaLite 可以逐部或批量整理本地影片。在同一页核对影片资料、封面与完整封套，再把 NFO、海报和剧照保存到影片旁，供 Jellyfin 读取。支持 Windows 和 macOS。

## 下载

| 平台 | 要求 | 下载 |
| --- | --- | --- |
| Windows **1.4.0** | Windows 10/11 x64 | [便携 ZIP](https://github.com/Noredge/JavMetaLite/releases/download/v1.4.0/JavMetaLite-v1.4.0-win-x64-portable.zip) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/v1.4.0) |
| macOS **1.2.0** | Apple Silicon · macOS 15+ | [App ZIP](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.2.0) |

Windows 内置浏览器需要 WebView2。Mac 版采用 ad-hoc 签名，未经公证。[Mac 首次启动指南](macos/README.md#first-launch)

## 界面预览

![Windows 1.4.0 的影片队列、封面、完整封套和资料](docs/images/windows-1.4.0-workspace.zh-Hans.png)<br>
<sub>Windows 1.4.0</sub>

![macOS 工作台中的影片队列、本地图片和保存设置](docs/images/macos-1.2.0-workspace.zh-Hans.png)<br>
<sub>macOS 1.2.0</sub>

[更多截图](docs/SCREENSHOTS.md) · 图片与资料均为合成演示。

## 主要功能

- 拖入影片或扫描文件夹，先核对本地资料。支持 CD1/CD2 分组和批量处理。
- 输入番号，使用 LibreDMM、R18.dev 或自定义来源查询。JAVLibrary 支持手动网页查询。
- 编辑 NFO，挑选海报、横版封套和剧照。独立影片目录可保留原有的 `movie.nfo` 和图片文件名。
- 保存前预览变更，可原地保存或整理到指定文件夹。界面支持简体中文、繁体中文、英语和日语。

## 从源码构建

安装 Git 和 [global.json](global.json) 指定的准确 .NET SDK，克隆仓库后在根目录执行：

**Windows（PowerShell）**

```powershell
dotnet build .\windows\JavMetaLite.App\JavMetaLite.App.csproj -c Release
.\scripts\New-ReleasePackage.ps1
.\scripts\Test-PortablePackage.ps1
```

**macOS（需带 macOS 15+ SDK 的 Xcode 或 Command Line Tools）**

```sh
./scripts/macos/package.sh --arch arm64 --configuration Release --sign-mode adhoc
./scripts/macos/test.sh --arch arm64 --configuration Release
```

首次构建会还原 NuGet 依赖。产物目录：Windows 为 `release/`，macOS 为 `artifacts/macos/`。 [Windows](windows/README.md) · [macOS](macos/README.md)

[仓库结构](docs/maintainer/REPOSITORY.md) · [文档](docs/README.md) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
