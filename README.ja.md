# JavMetaLite

<img src="windows/JavMetaLite.App/Resources/Brand/JavMetaLite-64.png" width="64" alt="JavMetaLite icon">

[简体中文](README.zh-Hans.md) · [繁體中文](README.zh-Hant.md) · [English](README.md) · **日本語**

[![Windows CI](https://github.com/Noredge/JavMetaLite/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Noredge/JavMetaLite/actions/workflows/ci.yml)
[![macOS CI](https://github.com/Noredge/JavMetaLite/actions/workflows/macos.yml/badge.svg?branch=main)](https://github.com/Noredge/JavMetaLite/actions/workflows/macos.yml)

JavMetaLite は Windows と macOS で使える動画整理アプリです。作品情報とジャケットを並べて確認し、Jellyfin で読み込める NFO、ポスター、スチル画像を動画と同じフォルダーに保存できます。複数作品の一括処理にも対応しています。

## ダウンロード

| プラットフォーム | 動作環境 | ダウンロード |
| --- | --- | --- |
| Windows **1.4.0** | Windows 10/11 x64 | [ポータブル ZIP](https://github.com/Noredge/JavMetaLite/releases/download/v1.4.0/JavMetaLite-v1.4.0-win-x64-portable.zip) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/v1.4.0) |
| macOS **1.2.0** | Apple Silicon · macOS 15 以降 | [App ZIP](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip) · [SHA-256](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip.sha256) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.2.0) |

Mac 版の ZIP とチェックサムを同じフォルダに保存し、そこで `shasum -a 256 -c JavMetaLite-macOS-arm64-Release-adhoc.zip.sha256` を実行してください。

Windows の内蔵ブラウザーには WebView2 が必要です。macOS 版はアドホック署名のみで未公証です。[初回起動ガイド](macos/README.md#first-launch)をご覧ください。Intel Mac は未検証です。

## 画面紹介

![Windows 1.4.0 のキュー、ポスター、ジャケット全体、作品情報](docs/images/windows-1.4.0-workspace.ja.png)<br>
<sub>Windows 1.4.0</sub>

![macOS の作品一覧、ローカル画像と保存設定](docs/images/macos-1.2.0-workspace.ja.png)<br>
<sub>macOS 1.2.0</sub> · [1.2.0 の変更点](CHANGELOG.md#macos-120)

保存前の変更内容と操作結果を作品ごとに折りたたんで表示します。作品をクリックすると変更の詳細を確認でき、保存後はファイル名をクリックして Finder で保存先を開けます。

[その他のスクリーンショット](docs/SCREENSHOTS.md) · 画像とデータは合成デモです。

## 主な機能

- 動画の追加やフォルダーのスキャン、CD1/CD2 のグループ化、キューでの一括確認。
- LibreDMM（標準・推奨）、R18.dev、カスタムの複数取得元に対応。JAVLibrary は手動 Web 検索のみ。
- ローカル NFO の編集、画像の取得元とスチル画像の選択、NFO・ポスター・fanart・任意のスチル画像（`extrafanart`）の出力。
- 作品専用フォルダーの `movie.nfo` と画像に対応。単一動画を元のフォルダーに保存する場合は、その命名を維持します。
- 品番を直接検索できます。動画をドロップした場合は、ローカル情報を確認してから取得元を選んで検索できます。
- 保存前の変更プレビュー、動画の元の場所への保存または指定フォルダーへの整理。簡体字中国語・繁体字中国語・英語・日本語に対応。

## ソースからビルド

Git と [global.json](global.json) 指定の .NET SDK をインストールし、リポジトリをクローンしてルートで実行します。

**Windows（PowerShell）**

```powershell
dotnet build .\windows\JavMetaLite.App\JavMetaLite.App.csproj -c Release
.\scripts\New-ReleasePackage.ps1
.\scripts\Test-PortablePackage.ps1
```

**macOS（macOS 15 以降の SDK を含む Xcode または Command Line Tools）**

```sh
./scripts/macos/package.sh --arch arm64 --configuration Release --sign-mode adhoc
./scripts/macos/test.sh --arch arm64 --configuration Release
```

初回ビルド時に NuGet パッケージを復元します。出力先は Windows が `release/`、macOS が `artifacts/macos/` です。 [Windows](windows/README.md) · [macOS](macos/README.md)

## リポジトリ構成

| ディレクトリ | 用途 |
| --- | --- |
| [windows/](windows/README.md) | Windows アプリとテスト |
| [macos/](macos/README.md) | macOS ネイティブアプリ、Worker とテスト |
| [shared/](shared/README.md) | 共通 Core、ポータブル画像処理とテスト |
| [docs/](docs/README.md) | 利用ガイド、技術文書と過去の記録 |
| [scripts/](scripts/README.md) | ビルド、テスト、リリースツール |

[ドキュメント](docs/README.md) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
