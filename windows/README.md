# Windows

JavMetaLite runs on Windows 10 and 11 (x64). The portable ZIP includes the .NET runtime. The embedded browser requires Microsoft Edge WebView2.

## Quick start (Windows)

1. Extract the [published Windows 1.4.0 ZIP](https://github.com/Noredge/JavMetaLite/releases/download/v1.4.0/JavMetaLite-v1.4.0-win-x64-portable.zip) and run `JavMetaLite.exe`.
2. Press **Ctrl+O** or drop files and folders together. Review the recognized movies and any multipart groups before adding them.
3. Inspect the local NFO and artwork. Choose a provider to look up a catalog number or search the checked movies. LibreDMM is the default. R18.dev may rate-limit batches.
4. Edit the details, choose outputs and a destination in **Save settings**, then check the planned changes before saving.

## Windows 1.4.1

![Movie queue, poster and metadata in Windows 1.4.0](../docs/images/windows-1.4.0-workspace.en.png)

- **Ctrl+F** finds IDs, titles and filenames, including the names of individual CD parts. **Enter** opens the first result and **Esc** clears the query. **F2** toggles editing.
- Filtering preserves the checked movies. **Ctrl+S** starts saving all checked movies, including hidden ones. Choose **Check visible only** first to process just the matches.
- In the [save preview](../docs/images/windows-1.4.0-save.en.png), check the destination, replacements and verification mode. Full SHA-256 verification is the default for cross-drive moves. Fast copy skips full movie hashes. Keep full verification enabled for important media.
- In a batch, expand a movie to see its paths and file actions. **Expand all** opens every row and **Collapse all** closes them. In a single-movie preview, expand a group of new stills to copy individual paths.
- If a source file changes after preview, reload the movie and check the plan again. Keep the original files, temporary folders and logs if recovery is incomplete.

## Local files and privacy

The queue lasts until you close the app. Removing a queue entry leaves its movie on disk. Confirming deletion in the artwork viewer removes the selected local files immediately. Shared stills are read-only in the viewer.

Back up important files. Searches contact external providers that may return adult content. Observe their terms and applicable age restrictions.

## Build and run

From the repository root, in PowerShell:

```powershell
dotnet build .\windows\JavMetaLite.App\JavMetaLite.App.csproj -c Release
dotnet run --project .\windows\JavMetaLite.App\JavMetaLite.App.csproj -c Release --no-build
.\scripts\Test-Automated.ps1
.\scripts\New-ReleasePackage.ps1
.\scripts\Test-PortablePackage.ps1
```

The first build restores NuGet packages and needs network access. Find the portable EXE and ZIP in `release/`. Logs and preferences are under `%LOCALAPPDATA%\JavMetaLite`.

## Projects

| Directory | Purpose |
| --- | --- |
| `JavMetaLite.App/` | WPF application, UI resources and WebView2 integration |
| `JavMetaLite.Imaging.Windows/` | Windows image processing |
| `JavMetaLite.SmokeTests/` | Core behavior smoke tests |
| `JavMetaLite.RegressionTests/` | File transactions and save regressions |
| `JavMetaLite.UiSmokeTests/` | WPF behavior, layout and performance checks |

[Shared components](../shared/README.md) · [Testing](../docs/windows/TESTING.md) · [Maintenance](../docs/maintainer/MAINTENANCE.zh-Hans.md) · [Scripts](../scripts/README.md)
