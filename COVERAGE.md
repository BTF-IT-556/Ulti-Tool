# Ulti-Tool feature coverage

Checked against the requested Partition Wizard and Power Data Recovery editions and the supplied feature lists. No product keys, feature tiers, device licensing or recovery quotas. A capability in this guide means code exists. Hardware changes have not been validated on real media. Use backups and test with expendable devices before relying on any write.

Direct means Ulti-Tool implements the workflow, sometimes using Windows APIs. Integrated means a Windows command runs with output inside the app. Handoff means a separate Windows tool opens and owns all actions. Partial describes the exact subset. Missing means no implementation.

## Disk and partition management

- Direct — Physical disk list and map, model, disk number, hardware IDs, letters, bus, partition scheme, size, health, logical and physical sector sizes, partition offsets, type, file system, alignment and available free space when reported. Gaps may include reserved bytes. Narrow segments have a minimum display width.
- Integrated — Initialize an uninitialized disk to MBR or GPT. Create an aligned partition with a specified size, request a letter, then format separately. Windows Storage determines placement and supported sizes.
- Integrated — Delete one data partition or clear all eligible data partitions to RAW. Clearing loses access to data. It is not a secure overwrite.
- Integrated — Quick or full format to NTFS, FAT32 or exFAT. Change allocation units at format time, from 4 KiB through 2 MiB where Windows supports them. No in-place cluster resizing. Full format does not guarantee flash sanitization.
- Integrated — Shrink, resize or extend into adjacent available space, subject to Windows limits. Split by shrinking then creating an unformatted partition. Partial failure can leave free space. No automatic rollback.
- Missing — Move a partition, merge partitions while preserving data, realign existing data or align all partitions in place. Alignment is checked and new partitions request 1 MiB alignment.
- Integrated — Change volume label, assign or change letter, remove letter, set active or inactive on MBR data partitions. Removing a letter is not a hidden partition attribute.
- Missing — Hide or unhide by partition attribute, edit type IDs or volume serials, change primary to logical or logical to primary, rebuild MBR boot code, reconstruct boot partitions.
- Missing — Nondestructive FAT/FAT32 to NTFS and NTFS to FAT, nondestructive conversion of data disks between MBR and GPT. Reformatting or clearing is destructive.
- Integrated — OS MBR to GPT validation only via MBR2GPT. No conversion of live system disks, no reverse GPT to MBR OS conversion, firmware switching or boot repair.
- Direct — Copy disks by reading the entire source, writing and comparing bytes. Only identifiable external non-system sources with lockable volumes and a distinct uninitialized USB destination. Equal sector sizes required. Larger targets for MBR only. No cloning onto existing volumes, shrinking during copy or automatic target resizing.
- Partial — Whole-disk and single-partition copy to new raw image files on another disk, including live system data if accessible. No VSS consistency, direct partition restore, system disk cloning, bootable OS migration to SSD/HDD or automatic boot fixes. Windows system image backup is a separate handoff where available.
- Missing — Secure disk wipe, device sanitize, permanent partition or dynamic volume erasure. Full formatting, deleting partitions and zeroing visible blocks are different from secure device erasure.
- Safety — Editing is restricted to identified online non-system external basic data disks, administrator access, confirmed targets and supported Windows providers. Recovery, boot, protected, dynamic or ambiguous targets can be rejected. No command is issued on connection to change a drive.

## Diagnostics, data and encryption

- Direct — Manual Virus scan and saved combined or virus-only profile. Automatic and manual scans share a saved provider. The private kit runs the pinned portable engine with local signatures. The public source does not include this runtime.
- Integrated — Microsoft Defender custom scanning when active and current, with remediation disabled for this request. Command output in Activity. Return status alone is treated as inconclusive. Windows policies and real-time protection apply separately.
- Direct — BadUSB warning-only monitoring for HID and keyboard arrivals, device container correlation and optional script-host timing. No keystrokes or command lines. No prevention. Script filename indicators are reported during ClamAV file listing.

- Direct — Per-disk sampled or full sector reads and full partition reads with progress, coverage and failed block locations. No repairs. Metadata-based Windows health plus SMART-style failure prediction and associated reliability counters, where exposed. A bridge can withhold them.
- Integrated — CHKDSK reporting without repair switches. Explorer handoff for mounted partitions. Device status, errors and incomplete evidence are distinct.
- Direct — Sequential and random read benchmark with timing and IOPS. Separate sequential and random file write benchmark using a new temporary file after confirmation on eligible external volumes. Results depend on caching, free space and device state.
- Direct — Largest-file analysis across all mounted letters of one physical disk. Logical bytes, not allocated clusters. Links, offline, empty and inaccessible files can be omitted. No simultaneous cross-disk treemap.
- Partial — Compare files by size and SHA-256 and select a match in Explorer. Manual review for hard links and deletion in Explorer. No automatic deletion.
- Integrated — BitLocker status via manage-bde. Handoff to Windows BitLocker controls for available enable, disable and unlock flows. No key collection, dedicated lock command or coordinated BitLocker-safe resize. Avoid editing encrypted volumes.
- Direct — Topmost connection prompt, saved Ask / Always / Manual preference and switch, cancellation, tray monitoring, detection by bus/removable status including USB fixed disks. Windows Storage and legacy inventory can differ. A connection must be observed by Windows. Internal-looking devices such as Thunderbolt NVMe may require manual choice.
- Direct — ClamAV file-list workflow with official signatures, manual FreshClam updates, database age validation, file and error totals. Automatic mode runs the same quick checks. Missing permission or signatures never counts as success.

## Dynamic storage and offline tools

- Handoff — Windows Disk Management can provide dynamic volume creation, deletion, formatting, shrink/extend, label, letter, properties, exploration and conversion of an empty dynamic disk to basic where supported. Availability varies. No integrated dynamic volume management, move, copy, wipe, cluster changes, direct surface tests on complex logical layouts or nondestructive dynamic-to-basic conversion.
- Handoff — Windows Recovery Drive can prepare Windows recovery USB media on supported PCs. It does not include Ulti-Tool. No integrated WinPE builder for USB, CD or ISO and no offline UEFI boot validation.
- Platform — Designed for x64 Windows 10/11 with desktop .NET Framework 4.8. Windows Server Desktop Experience may provide dependencies but has not been tested. No Server Core, ARM native, older Windows or WinPE support claim.

## Power Data Recovery capabilities

- Direct — Search a chosen raw disk or partition image for lost NTFS, FAT12/16/32 or exFAT boot records. Extract candidate ranges as separate files. This can recover a volume image without writing a partition table. Cannot restore partitions in place. Signatures can be stale or false positives.
- Direct — Quick deleted-file discovery in FAT12/16/32 partition images using short entries and a free contiguous cluster check. First character and long name may be lost. No fragmented reconstruction. No NTFS MFT undelete, exFAT deleted-directory parser, HFS+ catalog recovery or RAID reconstruction.
- Direct — Deep marker search for contiguous JPEG, PNG and PDF candidates in raw images irrespective of file system. May include live files, partial marker matches, thumbnails and corrupt data. No arbitrary license limit. Available RAM, space, Windows paths and device throughput limit work.
- Partial — Basic HDD, SSD, USB, SD and external disk data through imaging. Select a partition to image it. No direct targeted deleted search by Desktop, folder or Recycle Bin path. No reassembly of simple, spanned, striped, mirrored or RAID-5 dynamic sets. An already reconstructed raw image can be read.
- Direct — Browse partial results and export while searching. Name/type keyword, byte range and date filters. Modification dates require metadata. Save the current index to .dgr and load against the original image without repeating the search. An index contains no recovered content. No MiniTool .rss compatibility.
- Partial — Preview JPEG/PNG candidates up to 16 MiB in a standard session, plus raw text and header bytes. No rendered Office/PDF document, audio playback or video playback. Export selected ranges as .bin for inspection in a safe environment.
- Missing — Custom bootable recovery environment, unbootable machine workflow, validated Windows Server coverage, recovery guarantees and full file format parity. SSD TRIM, encryption and overwrites may preclude recovery.

Official checklists
https://www.partitionwizard.com/comparison.html
https://www.minitool.com/data-recovery-software/power-data-recovery-comparison.html
