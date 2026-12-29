# Third-party notices and provenance

The public project distributes its own source and UT graphics plus license references. It does not bundle an antivirus engine, database, Microsoft runtime, driver or installation package. The local offline kit is separate and private. Do not upload that kit, its engine or its signatures with a public release.

## Optional ClamAV

The application invokes separate clamscan and freshclam processes. It does not compile or link libclamav. The pinned optional Windows package is [ClamAV 1.5.5 x64](https://www.clamav.net/downloads/production/clamav-1.5.5.win.x64.zip), published by the ClamAV project and Cisco Talos. [Release and source](https://github.com/Cisco-Talos/clamav/releases/tag/clamav-1.5.5) · [upstream licensing](https://github.com/Cisco-Talos/clamav/blob/clamav-1.5.5/README.md#license) · [verification instructions](https://docs.clamav.net/manual/Installing.html#verifying-clamavnet-downloads-with-gpg).

The archive digest from the publisher's GitHub release metadata is SHA-256 `90169f5e551010bfbd0208b50d9b2fa8988ef396cccbd46b0cc8cae03e22a4a4`. The packaged files were checked against this archive, and src/engine.sha256 records hashes. This is digest verification, not a claim that a detached GPG signature was verified. Update the pins together with a reviewed runtime upgrade.

ClamAV is GPL version 2. The exact [upstream license text and OpenSSL exception](third-party/ClamAV/COPYING.txt) and [upstream component notices](third-party/ClamAV/COPYING/) are included as received. The OpenSSL linking exception applies under the conditions in the relevant upstream files. It does not grant a general exemption. The optional UnRAR modules are dynamically loaded and have separate restrictions, including the restriction against re-creating the RAR compression algorithm from the decompression code. See [COPYING.unrar](third-party/ClamAV/COPYING/COPYING.unrar).

The upstream COPYING directory includes notices for bzip2, curl, file, getopt, LGPL components including libmspack, LLVM, LZMA, PCRE, regex, UnRAR, YARA and zlib. Also consult the [tagged sources](https://github.com/Cisco-Talos/clamav/tree/clamav-1.5.5) for file-specific copyright statements including BSD conversions and PNG checks. Keep upstream attribution intact.

The Windows ZIP also supplies dependencies such as OpenSSL 3, json-c, libxml2, nghttp2, PCRE2, PDCurses, pthreads and Microsoft Visual C++ runtime DLLs. The manifest pins the actual files rather than asserting unverified component versions. The upstream notices are not a complete independent Windows dependency audit. Before any external runtime redistribution, verify all component versions, source and build-script obligations under [GPLv2](https://www.gnu.org/licenses/old-licenses/gpl-2.0.html), any corresponding-source offer, Microsoft redistribution rights, database distribution terms and the notices for every DLL. A web link alone should not be treated as satisfying source obligations. These items remain open. FreshClam data comes from the official service and is outside the MIT license.

## Windows and tooling

Windows .NET Framework 4.8, WPF, WMI, PowerShell, Storage, Defender, CHKDSK, Disk Management and other Windows utilities are system prerequisites under Microsoft's terms. They are not copied into the public project. Segoe UI and Segoe MDL2 Assets are referenced by installed name only. No font files are supplied. Microsoft Defender is optional and subject to its local policy. No third-party skill or CLI is an app dependency.

The selected UT artwork was supplied for this project. Earlier concept artwork is excluded from public source. The product names referenced for feature comparison belong to their respective owners. No MiniTool code, branding, binaries, license keys or services are used.
