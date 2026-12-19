# JavMetaLite

<img src="windows/JavMetaLite.App/Resources/Brand/JavMetaLite-64.png" width="64" alt="JavMetaLite icon">

[简体中文](README.zh-Hans.md) · [繁體中文](README.zh-Hant.md) · [English](README.md) · **日本語**

[![Windows CI](https://github.com/Noredge/JavMetaLite/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/Noredge/JavMetaLite/actions/workflows/ci.yml)
[![macOS CI](https://github.com/Noredge/JavMetaLite/actions/workflows/macos.yml/badge.svg?branch=main)](https://github.com/Noredge/JavMetaLite/actions/workflows/macos.yml)

JavMetaLite は Windows と macOS で使える動画整理アプリです。作品情報とジャケットを並べて確認し、Jellyfin で読み込める NFO、ポスター、スチル画像を動画と同じフォルダーに保存できます。複数作品の一括処理にも対応しています。

## ダウンロード

| プラットフォーム | 動作環境 | ダウンロード |
| --- | --- | --- |
| Windows **1.4.1** | Windows 10/11 x64 | [ポータブル ZIP](https://github.com/Noredge/JavMetaLite/releases/download/v1.4.1/JavMetaLite-v1.4.1-win-x64-portable.zip) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/v1.4.1) |
| macOS **1.2.0** | Apple Silicon · macOS 15 以降 | [App ZIP](https://github.com/Noredge/JavMetaLite/releases/download/macos-v1.2.0/JavMetaLite-macOS-arm64-Release-adhoc.zip) · [Release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.2.0) |

Windows 版の内蔵ブラウザーには WebView2 が必要です。Mac 版はアドホック署名済みで、Apple の公証は受けていません。[Mac 版の初回起動ガイド](macos/README.md#first-launch)

## 画面紹介

![Windows 1.4.0 のキュー、ポスター、ジャケット全体、作品情報](docs/images/windows-1.4.0-workspace.ja.png)<br>
<sub>Windows 1.4.0</sub>

![macOS の作品一覧、ローカル画像と保存設定](docs/images/macos-1.2.0-workspace.ja.png)<br>
<sub>macOS 1.2.0</sub>

[その他のスクリーンショット](docs/SCREENSHOTS.md) · 画像とデータは合成デモです。

## 主な機能

- 動画をドロップするかフォルダーをスキャンして、ローカルの情報を確認できます。CD1/CD2 のグループ化と一括処理に対応しています。
- 品番から LibreDMM、R18.dev、カスタムの取得元を検索できます。JAVLibrary は手動の Web 検索に対応しています。
- NFO を編集し、ポスター、ジャケット、スチル画像を選べます。作品専用フォルダーでは既存の `movie.nfo` と画像のファイル名を維持できます。
- 変更内容を確認してから、元の場所に保存するか、指定したフォルダーに整理できます。表示言語は日本語、英語、中国語（簡体字・繁体字）です。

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

[リポジトリ構成](docs/maintainer/REPOSITORY.md) · [ドキュメント](docs/README.md) · [Changelog](CHANGELOG.md) · [MIT License](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)
