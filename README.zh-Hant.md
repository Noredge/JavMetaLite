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
| macOS **1.2.0** | Apple Silicon · macOS 15+ | [App ZIP](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip) · [SHA-256](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip.sha256) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.2.0) |

在存放 Mac 安裝包與校驗檔的資料夾執行 `shasum -a 256 -c JavMetaLite-macOS-arm64-Release-adhoc.zip.sha256`。

Windows 內建瀏覽器需要 WebView2。macOS 套件採用 ad-hoc 簽署，尚未公證，詳見[首次啟動指南](macos/README.md#first-launch)。Intel Mac 尚未驗證。

## 介面預覽

![Windows 1.4.0 的影片佇列、封面、完整封套與資料](docs/images/windows-1.4.0-workspace.zh-Hant.png)<br>
<sub>Windows 1.4.0</sub>

![macOS 工作區中的影片佇列、本機圖片與儲存設定](docs/images/macos-1.2.0-workspace.zh-Hant.png)<br>
<sub>macOS 1.2.0</sub> · [查看 1.2.0 更新內容](CHANGELOG.md#macos-120)

儲存預覽與操作結果依影片分組，預設收合。展開單部影片即可核對變更，儲存後可點選結果中的檔名，在 Finder 中找到檔案。

[更多擷圖](docs/SCREENSHOTS.md) · 圖片與資料均為合成示範。

## 主要功能

- 加入影片或掃描資料夾，將 CD1/CD2 分組為一部影片，在佇列中批次審核。
- 支援 LibreDMM（預設建議）、R18.dev 與自訂多來源；JAVLibrary 僅供手動網頁查詢。
- 編輯本機 NFO、選擇圖片來源與劇照，產生 NFO、海報、fanart 與選用的劇照（`extrafanart`）。
- 支援獨立影片資料夾的 `movie.nfo` 與資料夾層級圖片，普通單片原地儲存保留其命名。
- 可直接查詢番號，也可拖入影片先核對本機資料，再選擇來源連線查詢。
- 儲存前預覽檔案變更，可保持影片原位或整理到指定資料夾；支援簡、繁、英、日四語言。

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

## 儲存庫導覽

| 目錄 | 用途 |
| --- | --- |
| [windows/](windows/README.md) | Windows 應用程式與測試 |
| [macos/](macos/README.md) | macOS 原生應用程式、Worker 與測試 |
| [shared/](shared/README.md) | 共用 Core、可攜式影像處理與測試 |
| [docs/](docs/README.md) | 使用指南、長期技術文件與歷史記錄 |
| [scripts/](scripts/README.md) | 建置、測試與發佈工具 |

[文件](docs/README.md) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
