# Development and testing

Use Windows and the .NET SDK pinned in `global.json`.

## Automated gate

```powershell
./scripts/Test-Automated.ps1
```

This runs Core smoke tests, file-transaction regressions, WPF UI tests and package-definition checks. Tests use synthetic media and mocked website responses, not your media library or live scraper services.

WPF tests cover source selection, queue navigation, image preview, four-language layout and save safety. Cleanup regressions cover single/CD saves, both verification modes, cancellation, simulated device loss, locked temporary files and committed saves with cleanup warnings. Confirmed-part tests cover explicit ordering, unchanged automatic discovery, atomic saving, cancellation and existing-video protection. WPF checks cover choosing one duplicate, skipping, canceling, forced save preview, part ordering and dark list colors. Run a transaction category separately with:

```powershell
dotnet run --project windows/JavMetaLite.RegressionTests -c Release -- --category folder-sidecar
dotnet run --project windows/JavMetaLite.RegressionTests -c Release -- --category save-safety
```

The `save-safety` category injects changes before and after publication. It covers same-length movie replacements, the last CD in a set, modified staging files, rollback with unrelated empty directories, locked artwork, overwrite consent, shared stills and NFO round trips. It checks output bytes and recovery paths.

Preview captures the identity, size and timestamps of each video. On local NTFS it also records the change time. Other Windows volumes and NTFS without change-time support use a sample of up to 12 KiB. The preview check does not prove byte-for-byte equality. The default full transfer hashes the entire movie and staged copy, then rechecks the source and published file before retiring the original. Fast copy skips those full movie hashes. Both modes check generated NFO and artwork against the content written during staging.

To test the local viewer on a chosen volume, pass a writable scratch directory. The test uses synthetic images and covers cancellation, replacement, edits with the same timestamp, shared stills, a newly added movie and partial failure.

```powershell
dotnet run --project windows/JavMetaLite.UiSmokeTests -c Release -- --artwork-safety E:\TestScratch
```

To test real file IDs across renames, pass two existing writable directories on different drives. Use an NTFS directory first and an exFAT directory second to reproduce the Windows exFAT case. The suite creates disposable subdirectories for synthetic media, tests both transfer directions and moves within the second drive, then removes its fixtures. It covers both copy modes, rollback after publication, external edits and replacement by an identical file during a move.

```powershell
dotnet run --project windows/JavMetaLite.RegressionTests -c Release -- --volume-pair C:\TestScratch E:\TestScratch
```

To exercise the WPF progress and close prompts across real drives, run the following command with a fresh output folder on a different volume from `TEMP`. The test creates disposable videos and writes screenshots to the chosen directory.

```powershell
dotnet run --project windows/JavMetaLite.UiSmokeTests -c Release -- --transfer-close artifacts/transfer-close
```

For interactive review, run the keyboard and layout suites on a Windows desktop.

```powershell
dotnet run --project windows/JavMetaLite.UiSmokeTests -c Release -- --keyboard artifacts/keyboard
dotnet run --project windows/JavMetaLite.UiSmokeTests -c Release -- --layout
```

The keyboard checks cover an active draft, a filtered or collapsed queue, input method composition, disabled commands and the output drawer. Ctrl+O adds movies. Ctrl+F opens queue search. Enter moves to the first match and Esc clears the search. F2 toggles editing. Ctrl+S keeps its existing scope of checked movies, including hidden ones. Only the explicit visible-only action replaces the current selection with the search results.

## Documentation screenshots

Use a Windows desktop with the pinned SDK. Choose a new output directory for each capture.

```powershell
dotnet run --project windows/JavMetaLite.UiSmokeTests -c Release -- --screenshots artifacts/screenshots
```

The command renders the WPF windows with fictional local movies and a sample save plan. It never executes the plan or captures the desktop. Review the four workspaces and save previews, the filtered dark workspace and the two artwork views. Copy only the reviewed PNGs into `docs/images/`, update the four READMEs and [gallery](../SCREENSHOTS.md), and remove superseded Windows captures.

To reproduce the compact batch preview with 14 fictional movies and 227 actions, use a fresh directory for each language. The gallery uses `batch.png` from each run.

```powershell
dotnet run --project windows/JavMetaLite.UiSmokeTests -c Release -- --preview-rows artifacts/batch-en en light
dotnet run --project windows/JavMetaLite.UiSmokeTests -c Release -- --preview-rows artifacts/batch-zh-Hans zh-Hans light
```

## Portable package

```powershell
./scripts/New-ReleasePackage.ps1
./scripts/Test-PortablePackage.ps1
```

The package check verifies the actual ZIP inventory, EXE version, README, licenses and SHA-256. Windows CI runs both packaging scripts and uploads the verified ZIP for version tags and manual runs with packaging enabled. Validate the artifact from the release commit rather than substituting an older local ZIP.

## Optional performance checks

To time a full SHA-256 transfer, supply a new directory on a different volume from `TEMP`. The remaining arguments set MiB per part (1–1024), measured rounds (1–10), and parts per movie (1–3). The destination must have enough space for one entire movie. Use a different directory for each run.

```powershell
dotnet run --project windows/JavMetaLite.RegressionTests -c Release -- --transfer-performance artifacts/verify-single 256 5 1
dotnet run --project windows/JavMetaLite.RegressionTests -c Release -- --transfer-performance artifacts/verify-parts 128 3 2
```

The benchmark writes `transfers.json`. Exclude the warm-up row and compare the median elapsed time on the same devices. Input generation, planning and an independent SHA-256 readback are outside the timer. The OS file cache stays enabled. Each round verifies output bytes, cleanup and progress accounting for four full passes. The phases are copy with hashing, staged readback, then source and published-file readback before removing the original. Windows can overlap the last two reads for parts of at least 4 MiB. The progress bar aggregates their byte counts. Time estimates appear after two seconds of transfer work and omit downloads and metadata commits.

Other optional tools include the following scripts.

- `scripts/Measure-Performance.ps1`: synthetic import/search measurements.
- `scripts/Test-SavePerformance.ps1`: save/download timing.
- `scripts/Test-ContinuousStability.ps1`: repeated operations in one WPF window.

For a directory containing many movies, measure the actual WPF import path including queue publication and duplicate detection. The flat-folder fixture uses empty synthetic video files without NFO or artwork. Each group of 64 jobs shares a directory inventory and rechecks it before publication.

```powershell
./scripts/Measure-Performance.ps1 -FlatFolder -Sizes "8,64,128,256" -Repetitions 3
```

Use each script's parameters to select a local SDK or output directory. Compare identical data and cache conditions; synthetic timings are not live-site speed guarantees.

## Manual checks

Live source availability, browser verification, Jellyfin scanning, image quality, real cross-drive/UNC behavior, permissions, antivirus and power-loss recovery require separate checks. Before release, inspect the packaged app and use disposable copies for save tests. Keep recovery files after an incomplete rollback.

See the [maintenance workflow](../maintainer/MAINTENANCE.zh-Hans.md).
