# Ulti-Tool feature ownership and validation

Use with COVERAGE.md. Only released, tested code counts as delivered. Each work item is one bounded feature for a specialist or the coordinating developer. Available specialist slots are reused in waves. Queued work has no active specialist until assigned. Keep the UI, build, packaging and shared tests under the coordinator's control. No hardware writes during development.

| Feature | Owner | State and evidence required |
| --- | --- | --- |
| Connection policy, Skip, topmost queue | Coordinator | Implemented. Repeat insertion, dismissal, pulse cancellation and WPF tests after changes. |
| ClamAV and Defender providers | Coordinator | 1.2.0. Engine hashes, harmless ClamAV fixture and Defender argument tests. Live Defender and policy integration unverified. |
| Offline USB workflow | Coordinator | 1.2.0 kit verified from packaged relative paths. Repeat after each release. |
| BadUSB device alerts | Coordinator | 1.2.0 synthetic HID, storage, process and script events. No live HID experiments or prevention claims. |
| Public source package and licensing | Coordinator | Audit tracked sources, upstream notices, archive and clean build. No push. |
| Native menus, update help, branding | Coordinator | Menu routing, small icon, embedded help and keyboard checks. |
| Guided partition to recovery copy-out | Coordinator | Integrate image creation with scanner and destination checks. |
| FAT12/16/32 undelete | Coordinator | Root and subdirectory recovery in partition images. Synthetic FAT12 tested. More geometry fixtures needed. |
| NTFS deleted entries | NTFS specialist | Active. Synthetic FILE records, resident and validated contiguous data, reuse and bounds. |
| exFAT deleted entries | exFAT specialist | Active. Boot, directory set, allocation bitmap, free/reused fixtures. |
| ZIP and Office data recovery | Document specialist | Active. Contiguous archives, bounded text preview and malformed inputs. |
| Lost volume search and copy-out | Coordinator | Existing NTFS/FAT/exFAT candidate tests. Still needs recoverable-volume validation and backup record handling. |
| HFS+ catalog | Unassigned | Needs fixtures with allocation and catalog validation. |
| Recycle Bin and folder recovery | Unassigned | Separate recoverable recycle items from existing-file searches. Test synthetic metadata. |
| Image previews | Coordinator | Existing bounded photo and raw previews. Add safe formats only with test evidence. |
| Audio/video recovery and preview | Unassigned | Add bounded container detection and nonexecuting preview. No untrusted autoplay. |
| Move and 4K realignment | Unassigned | Work on validated new disk images with readback and no source mutations. |
| Merge adjacent partitions | Unassigned | Requires safe file-system-aware copy and conflict handling. No delete-as-merge shortcut. |
| Partition metadata, hide/unhide | Unassigned | Test offline metadata changes, reject protected targets. |
| Allocation units | Coordinator | Format up to 2 MiB requested through Windows, unsupported combinations may fail. No in-place resizing. |
| FAT/NTFS conversion | Unassigned | Data-preserving conversions require independent round-trip fixtures. |
| MBR/GPT conversion | Unassigned | Validate ranges, integrity, backup records and boot limitations on data images. OS validation only today. |
| Dynamic disk management | Unassigned | Need consistent extents, simple/spanned/striped/mirrored/RAID-5 fixtures and safe conversion. |
| Copy and clone | Coordinator | Disk-to-empty USB guarded copy and verify, image capture. No physical write tests. |
| SSD/HDD migration | Unassigned | Needs offline consistency, boot partitions, firmware, BCD and restore verification. |
| BitLocker | Unassigned | Current status and Windows handoff. Require unlock-key safety and encryption-state gates for changes. |
| Disk and partition wipe | Unassigned | Define media-specific sanitization semantics, avoid secure-erase claims for USB flash. |
| WinPE media builder | Unassigned | Requires supported ADK and WinPE environment. Test image only, no actual media changes. |
| Multi-volume analyzer and duplicate handling | Coordinator | SHA-256 detection and manual Explorer review. In-app removal requires verified separate surviving copy. |
| Diagnostics and performance | Coordinator | Sector and error fixtures, CHKDSK report integration, confirmation for new scratch files. |
| Windows Server and offline boot | Unassigned | Requires target environment validation. |
