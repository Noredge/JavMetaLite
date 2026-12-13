# JavMetaLite

<img src="windows/JavMetaLite.App/Resources/Brand/JavMetaLite-64.png" width="64" alt="JavMetaLite icon">

[简体中文](README.zh-Hans.md) · **繁體中文** · [English](README.md) · [日本語](README.ja.md)

[![Windows CI](https://github.com/Noredge/JavMetaLite/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Noredge/JavMetaLite/actions/workflows/ci.yml)
[![macOS CI](https://github.com/Noredge/JavMetaLite/actions/workflows/macos.yml/badge.svg?branch=main)](https://github.com/Noredge/JavMetaLite/actions/workflows/macos.yml)

JavMetaLite 可逐部或批次整理本機影片。在同一頁核對影片資料、封面與完整封套，再將 NFO、海報和劇照存到影片旁，供 Jellyfin 讀取。支援 Windows 和 macOS。

## 下載

| 平台 | 需求 | 下載 |
| --- | --- | --- |
| Windows **1.4.0** | Windows 10/11 x64 | [可攜 ZIP](https://github.com/Noredge/JavMetaLite/releases/download/v1.4.0/JavMetaLite-v1.4.0-win-x64-portable.zip) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/v1.4.0) |
| macOS **1.2.0** | Apple Silicon · macOS 15+ | [App ZIP](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.2.0) |

Windows 內建瀏覽器需要 WebView2。Mac 版採用 ad-hoc 簽署，尚未公證。[Mac 首次啟動指南](macos/README.md#first-launch)

## 介面預覽

![Windows 1.4.0 的影片佇列、封面、完整封套與資料](docs/images/windows-1.4.0-workspace.zh-Hant.png)<br>
<sub>Windows 1.4.0</sub>

![macOS 工作區中的影片佇列、本機圖片與儲存設定](docs/images/macos-1.2.0-workspace.zh-Hant.png)<br>
<sub>macOS 1.2.0</sub>

[更多擷圖](docs/SCREENSHOTS.md) · 圖片與資料均為合成示範。

## 主要功能

- 拖入影片或掃描資料夾，先核對本機資料。支援 CD1/CD2 分組與批次處理。
- 輸入番號，使用 LibreDMM、R18.dev 或自訂來源查詢。JAVLibrary 支援手動網頁查詢。
- 編輯 NFO，挑選海報、橫式封套與劇照。獨立影片資料夾可保留原有的 `movie.nfo` 與圖片檔名。
- 儲存前預覽變更，可在原處儲存或整理到指定資料夾。介面支援簡體中文、繁體中文、英文與日文。

## 從原始碼建置

安裝 Git 和 [global.json](global.json) 指定的確切 .NET SDK，複製儲存庫後在根目錄執行：

**Windows（PowerShell）**

```powershell
dotnet build .\windows\JavMetaLite.App\JavMetaLite.App.csproj -c Release
.\scripts\New-ReleasePackage.ps1
.\scripts\Test-PortablePackage.ps1
```

**macOS（需含 macOS 15+ SDK 的 Xcode 或 Command Line Tools）**

```sh
./scripts/macos/package.sh --arch arm64 --configuration Release --sign-mode adhoc
./scripts/macos/test.sh --arch arm64 --configuration Release
```

首次建置會還原 NuGet 相依套件。輸出目錄：Windows 為 `release/`，macOS 為 `artifacts/macos/`。 [Windows](windows/README.md) · [macOS](macos/README.md)

[儲存庫結構](docs/maintainer/REPOSITORY.md) · [文件](docs/README.md) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
