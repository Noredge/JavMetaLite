# Changelog

## Windows 1.4.1

- Batch save previews start with one row per movie. Expand a row to review its paths and file actions, or expand and collapse the entire list.
- The destination, transfer mode for cross-drive copies, action count and warnings for conflicts, overwrites and removals stay visible when collapsed.
- Single-movie previews group three or more consecutive new stills. Replacements and removals remain separate. Save order, overwrite confirmation and verification are unchanged.

[Windows release](https://github.com/Noredge/JavMetaLite/releases/tag/v1.4.1)

## macOS 1.2.0

Build 54 · [macOS release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.2.0) · [Screenshots](docs/SCREENSHOTS.md#macos-120) · [Build from source](macos/README.md#build-and-test)

- Review local artwork and metadata side by side, compare field sources and choose stills from the workbench.
- Filter large queues while keeping checked movies in scope. **Check visible only** limits the next batch to the current matches.
- Preview changes by movie. Expand a row to inspect paths, the planned NFO title and any verified video copy. Conflicts and removal counts stay visible when collapsed.
- Track copy and verification progress separately. Open a movie in **Operation Results** to check source attempts or reveal saved files in Finder. Later edits leave the original result titles intact.

## Windows 1.4.0

- Find movies by catalog number, title or filename with Ctrl+F. Keep checked movies across filters or choose **Check visible only**. Use F2 to edit and Ctrl+S to review checked movies.
- Review the poster, full cover and details in a refreshed workspace. Check destination paths, transfer size and replacements before saving. Cancel while the app prepares a save.
- Recheck every movie part before moving or copying it. Detect replacements after preview and changes to newly generated NFO files or images before publication.
- Verify the source and published copy in parallel on large cross-drive transfers. Keep full SHA-256 verification on by default. Avoid rehashing untouched artwork when only metadata changes.
- Track renames on exFAT without reporting false conflicts. During rollback, preserve replaced files and unrelated folders.
- Keep shared stills in place when moving one movie out of a shared folder. Make them read-only in the viewer and recheck local images before deletion.
- Keep reviewed details when retyping the same catalog number with different capitalization or punctuation. Retry short file locks and check again for changes since preview.

[Windows release](https://github.com/Noredge/JavMetaLite/releases/tag/v1.4.0)

## Windows 1.3.0

- Add videos and folders together, select recognized movies on import, and manage a collapsible queue with thumbnails.
- Review metadata, the poster and the full cover in one workspace. Search checked movies again with another source or open a source page from the manual search menu.
- Save selected stills from an earlier source for the same movie, even when the latest source has no stills.
- Show overall transfer progress during batch saves and ask before closing during a cross-drive copy. Search and save totals are available on hover.
- Follow the Windows light or dark theme and keep the embedded browser profile in the user’s local app data folder.

[Windows release](https://github.com/Noredge/JavMetaLite/releases/tag/v1.3.0)

## macOS 1.1.0

- Review and edit movie details in the main window. Drop a movie to read its local metadata, then choose a source and click Search when ready.
- Look up a catalog number directly and link the movie later. Saving preserves untouched fields in its existing NFO and respects fields cleared during review.
- Compare posters and landscape covers, choose stills, and control which artwork gets saved. Generate a high-resolution poster from the full cover when available.

[macOS release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.1.0)

## Windows 1.2.4 and macOS 1.0.1 (build 52)

- Restore LibreDMM metadata and artwork lookup through the v1 movie API for single and batch searches.
- Preserve the selected work when importing a LibreDMM page for a shared catalog number.

[Windows release](https://github.com/Noredge/JavMetaLite/releases/tag/v1.2.4) · [macOS release](https://github.com/Noredge/JavMetaLite/releases/tag/macos-v1.0.1)

## 1.2.3

- Fix movie ID recognition during discovery for filenames containing dotted prefixes such as `mirror.example@ABF-391-U.mp4`.
- Keep unrelated files without IDs unrecognized; do not infer their IDs from the parent folder.
- Add parser and discovery-selection regression coverage, including U/UC suffixes and CD parts.

[Release notes](docs/archive/releases/windows/RELEASE-NOTES-v1.2.3.md)

## 1.2.2

- Scan multiple folders and select only recognized movie IDs during discovery.
- Fix IDs containing resolution-like numbers; stop auto-detecting numeric date-style IDs.
- Add pending/problem selection buttons and category counts without changing list filtering.
- Show complete scan diagnostics and distinguish permission denial from read failures.
- Resolve duplicate batch targets explicitly: save one, confirm ordered CD parts, or skip.
- Report incomplete temporary cleanup and preserve recovery errors after cancellation.

[Release notes](docs/archive/releases/windows/RELEASE-NOTES-v1.2.2.md)

## 1.2.1

- Read folder-level metadata and artwork in dedicated movie folders.
- Preserve recognized folder-level names during single-movie in-place saves.
- Distinguish explicit NFO content IDs and preserve PNG output encoding.
- Clean up empty source still-image folders after successful moves.
- Use consistent still-image terminology across four UI languages.

[Release notes](docs/archive/releases/windows/RELEASE-NOTES-v1.2.1.md)

## 1.2.0

- Batch review, CD grouping and source-specific search.
- Safer local metadata updates, image replacement and recovery.
- Faster queue/preview handling and improved four-language UI.
- Verified portable packages built by Windows CI.

[Release notes](docs/archive/releases/windows/RELEASE-NOTES-v1.2.0.md)

## Earlier releases

See [GitHub Releases](https://github.com/Noredge/JavMetaLite/releases). Internal preview plans and acceptance logs are not part of the public documentation.
