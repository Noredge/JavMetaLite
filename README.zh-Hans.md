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
| macOS **1.2.0** | Apple Silicon · macOS 15+ | [App ZIP](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip) · [SHA-256](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip.sha256) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.2.0) |

在 Mac 安装包和校验文件所在的目录运行 `shasum -a 256 -c JavMetaLite-macOS-arm64-Release-adhoc.zip.sha256`。

Windows 内置浏览器需要 WebView2。macOS 包使用 ad-hoc 签名，尚未公证，详见[首次启动指南](macos/README.md#first-launch)。Intel Mac 尚未验证。

## 界面预览

![Windows 1.4.0 的影片队列、封面、完整封套和资料](docs/images/windows-1.4.0-workspace.zh-Hans.png)<br>
<sub>Windows 1.4.0</sub>

![macOS 工作台中的影片队列、本地图片和保存设置](docs/images/macos-1.2.0-workspace.zh-Hans.png)<br>
<sub>macOS 1.2.0</sub> · [查看 1.2.0 更新内容](CHANGELOG.md#macos-120)

保存预览和操作结果按影片分组，默认收起。点开一部影片即可核对具体改动，保存后可在结果中点击文件名，在 Finder 里定位文件。

[更多截图](docs/SCREENSHOTS.md) · 图片与资料均为合成演示。

## 主要功能

- 添加影片或扫描文件夹，将 CD1/CD2 分组为一部影片，在队列中批量审核。
- 支持 LibreDMM（默认推荐）、R18.dev 和自定义多来源；JAVLibrary 仅用于手动网页查询。
- 编辑本地 NFO、选择图片来源与剧照，生成 NFO、海报、fanart 和可选的剧照（`extrafanart`）。
- 支持独立影片目录的 `movie.nfo` 与目录级图片，普通单片原地保存保留其命名。
- 可以直接查番号，也可以拖入影片先核对本地资料，再选择来源联网查询。
- 保存前预览文件变更，可保持影片原位或整理到指定文件夹；支持简、繁、英、日四语言。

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

## 仓库导航

| 目录 | 用途 |
| --- | --- |
| [windows/](windows/README.md) | Windows 应用与测试 |
| [macos/](macos/README.md) | macOS 原生应用、Worker 与测试 |
| [shared/](shared/README.md) | 共享 Core、可移植图像处理与测试 |
| [docs/](docs/README.md) | 使用指南、长期技术文档与历史记录 |
| [scripts/](scripts/README.md) | 构建、测试与发布工具 |

[文档](docs/README.md) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
