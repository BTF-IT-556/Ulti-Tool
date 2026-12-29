# Ulti-Tool patch notes

## 1.2.0 — 2026-12-29

- Added one-click virus-only checks and a saved connection profile for offline screening.
- Added optional local BadUSB arrival alerts, container correlation and opt-in process timing. Warnings cannot block input. Requested file checks report script and autorun indicators.
- Added offline packaging and an update workflow for definitions.
- Added installed ClamAV and Defender choices, the verified portable setup route and the silver-and-orange UT icon. Public source excludes all scanner payloads.
- Validation uses synthetic USB and script events, disposable file and disk fixtures and the packaged ClamAV engine. No live hardware tests or changes.

## 1.1.0 — 2026-12-29

First versioned local release under the Ulti-Tool name. The top-level launcher checks the selected build. Saved connection preferences carry over from the preview.

- Added native command menus, keyboard access, help, setup, patch notes and a built-in feature guide.
- Added partition editing with typed confirmation, alignment and size details, disk imaging, verified cloning to an uninitialized USB target, file system checks and read/write benchmarks.
- Added cross-volume space analysis and duplicate detection. Windows tools open separately for BitLocker, recovery media, system backup and dynamic storage.
- Added raw-image volume search, deleted FAT entries, deep carving, result filtering, preview, export during search and independent .dgr indexes.
- Validation uses simulated connections, WPF renders, synthetic disk bytes and one harmless generated ClamAV input. No physical writes were tested.
- Known limits include external-only editing, no live OS migration, incomplete file system recovery and no custom WinPE environment. See COVERAGE.md.

## Development previews — 2026-12-29

The early Driveglass builds established disk detection, the connection preference and sector checks. A user confirmed physical device detection and the Scan now / Skip prompt. A later preview made the prompt topmost, queued additional arrivals and added a portable verified ClamAV engine and definitions. The combined preview passed 59 checks including the harmless ClamAV fixture. These previews were not independent tagged Git releases.
