# Ulti-Tool

An independent Windows disk manager, removable-drive scanner and raw-image recovery workspace. Built in C# and WPF. There are no feature tiers. This is experimental software. Back up before using storage operations.

## Build and choose a scanner

The public source package does not contain an antivirus runtime, signatures or a compiled launcher. Use Windows x64 with .NET Framework 4.8 and PowerShell. From the project directory run

    .\build.ps1 -Test -Publish

This prepares a local launcher after validation. It does not publish online. No antivirus download happens during the build. Open Settings > Choose virus scanner.

- Portable ClamAV downloads the pinned official ZIP only when you choose Get portable ClamAV and confirm. Use a standard Windows session. Select Update signatures separately. Setup checks the published package SHA-256 before extracting the runtime into your local app data.
- Installed ClamAV uses the trusted Program Files installation. It does not execute a user-supplied command or search PATH.
- Microsoft Defender uses the installed custom-scan command with remediation disabled. Administrator access and active, current Defender are required. Windows real-time protection and cloud policy remain independent. Review Activity because the command status alone is ambiguous.

The selected provider applies to manual and connection checks. Choose Virus scan to bypass disk diagnostics. The Connection checks selector remembers Virus scan only or Combined checks. No other antivirus integration is implied.

**Privacy on a screening workstation.** Depending on [Microsoft Defender cloud and sample submission policy](https://learn.microsoft.com/en-us/microsoft-365/security/defender-endpoint/cloud-protection-microsoft-antivirus-sample-submission), Defender may send file samples or metadata to Microsoft. Ulti-Tool does not change those settings. For offline work use the portable ClamAV provider with current signatures on a network-isolated PC. Windows and other installed security software operate independently.

See [coverage](COVERAGE.md), [patch notes](CHANGELOG.md), [safety](TERMS.md), [MIT license](LICENSE) and [third-party notices](THIRD_PARTY.md).

Open Ulti-Tool.exe in the top-level project folder. Keep the build folder beside it. Exit older copies from the system tray first. The launcher checks its release file before starting it. This is a local Windows desktop utility with no feature paywalls, account, subscription or online app update service.

## First connection

1. Start the app before inserting the drive. Wait for “Watching connections”. Disks present on startup stay idle. Match disk number, bus, model, letters, capacity and hardware ID under Partitions.
2. The default Ask each time prompt is above ordinary windows even when the app is hidden. Choose Scan now or Skip. Closing it also skips that connection. The app never asks for a reason.
3. The Scan on connection switch remembers On or Off per user. Off selects Manual only and dismisses outstanding questions. On restores Ask or Always. Always uses a quick check. Cancel remains available for jobs already started. Scan now works in Manual only.
4. Use Hide in system tray to keep watching. Double-click the tray icon to return. Exit stops monitoring. There is no startup task, background service or AutoPlay change. The app cannot block file access by Windows or other programs.

## Read the results

Overview separates hardware, read coverage and ClamAV. Quick reads at most 256 evenly spaced 1 MiB blocks, including both ends. Full reads the entire physical disk. A failed block identifies a range, not an exact count of bad sectors. After 16 failed blocks the check stops. Full reads can take hours and stress a failing disk. If data matters, stop stressing a failing device and seek recovery advice before continuing.

Hardware uses Windows Storage health, failure prediction and exposed reliability counters. Many USB bridges supply little evidence. No prediction is a guarantee. Access denied, absent SMART details, partial checks and scanner warnings are shown separately. Activity is a bounded in-memory log for this session. Copy activity can include file paths.

Launch as a standard user for routine work. Exit first and right-click Ulti-Tool.exe, then choose Run as administrator for physical sector reads, raw image creation, cloning and disk changes. Use only a trusted local copy. A data-only environment or restricted Windows policy may block some operations.

## BadUSB warnings

With scanning on, optional input alerts watch new HID and keyboard interfaces without waiting for a drive letter. Shared Windows container IDs can link input and storage. A normal mouse, dock or keyboard may raise an alert. Process timing is opt-in under Setup and uses local process-start notifications. Only selected interpreter names starting within 12 seconds are noted. No command lines, keys or file content are collected by this monitor. Timing is not proof of origin. Off stops the monitors. Skip stops the scan choice for this connection. Independent device alerts may already have fired. No drivers, policy changes, blocking or input suppression are involved.

## ClamAV and private offline kits

The prepared folder contains official portable ClamAV 1.5.5 x64 and a snapshot of official databases. Use Setup > Update signatures in a standard session to refresh them regularly. Allow network access to the official FreshClam service. Updates go to %LOCALAPPDATA%\Driveglass\signatures. The historical Driveglass folder also stores on-connect.txt for compatibility. No system software is installed. If the portable package is missing, the app also checks Program Files\ClamAV.

Signatures older than seven days are blocked. The presence check reads database headers. The engine checks databases during the actual scan. ClamAV gets a temporary UTF-8 list of nonempty files on accessible drive letters. It skips links, offline placeholders and inaccessible paths. It never deletes, moves or quarantines a detection. Skips, encrypted content, size limits and missing scan counts may limit results. There is no assurance against all malware. Do not open flagged files. Review Activity. A crash can leave a temporary file list in local app data.

## Copy and change disks

Clone disk is available independently of scanning. A scan can be stopped before cloning. Back up first. Match hardware IDs before approving an overwrite. Cloning requires two different identifiable, non-system external disks. Close open files on the source. Destination must be an uninitialized, partition-free USB disk with matching logical sectors and capacity. An MBR source may use a larger target. RAW can still contain important data. Disconnecting during a write can ruin the target. Reconnect the clone alone because disk IDs are copied.

For a file copy of the whole disk or a partition, choose Save image and a new file on another physical disk. Images include unused space and private content. Live images can be inconsistent. The log shows a SHA-256 digest of data read. Interrupted exports leave uniquely named partial files.

Partitions offers supported changes only for identified external data disks. Read the exact target and consequence before typing the requested phrase. No undo. Do not disconnect, resize with another tool, or let the computer sleep while applying a change. External Windows tools have separate prompts and targets. Review those independently.

## Recovery

Work from an existing raw image or use Save image once. Choose Find volumes on a disk image. Export a candidate to a new .bin file and reopen that file for focused recovery. Quick FAT searches deleted short-name entries with free contiguous clusters in FAT12, FAT16 and FAT32 partition images. Deep search finds JPEG, PNG and PDF markers anywhere in an image. Neither method guarantees file integrity. Deleted content may already have been overwritten, trimmed or fragmented.

Review results during scanning. Filter by name or type, byte range and modification date when present. Ctrl or Shift selects multiple items. Export to a separate healthy disk, away from the damaged original. Inspect recovered .bin files before renaming or opening. Save results stores an independent .dgr index without file contents. Load results asks for the same original image and then the index. It checks size, timestamp and sampled content. Reopen only trusted results. No .rss compatibility is claimed.

## Development

Windows x64 with .NET Framework 4.8, WPF, Windows PowerShell 5.1 and Storage cmdlets. No .NET SDK required. Run .\build.ps1 -Test for fixture tests and a simulated render. Add -Clam for the verified engine test on one generated text file. Add -Publish to switch the local launcher after validation. This never publishes online. Use Ulti-Tool.exe --demo for simulated drives. See AGENTS.md for release steps, COVERAGE.md for limitations and CHANGELOG.md for patch notes.

ClamAV is separate third-party software. Its license files are in build\engine\clamav-1.5.5.win.x64\COPYING and COPYING.txt. Official release and source are at https://www.clamav.net/downloads and https://github.com/Cisco-Talos/clamav/releases/tag/clamav-1.5.5 . This independent project does not use MiniTool binaries, licenses or services.
