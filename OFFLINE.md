# Ulti-Tool offline workstation

Copy this entire private folder to a trusted local disk on the offline Windows 10/11 x64 computer. Keep the build folder with Ulti-Tool.exe. No system install, internet access, service, separate PowerShell script or ClamAV configuration is needed to scan. Windows must provide .NET Framework 4.8 and WMI. Do not run from a customer's flash drive.

1. Verify the transfer first. Keep the SHA-256 of SHA256SUMS separately from the transfer media. Run the verification below from the copied folder in PowerShell. Compare the first digest to the trusted one before checking the listed files.
2. Start Ulti-Tool.exe as a standard user, then check Setup. Choose Portable ClamAV. Check the daily build date and the PC clock. The portable kit defaults to Virus scan only on first run. The automatic policy is shared with any previous installation for the same Windows user.
3. Plug in a drive after “Watching connections”. Match model, size and letter. Use Scan now to run the selected profile or Skip to leave it idle. At any time select a disk and press Virus scan for the antivirus alone. Review Activity for detections, limits and unexpected scripts. No finding certifies a device safe.
4. Optional BadUSB warnings observe interface arrival events and can flag keyboard and storage in a shared device container. Setup can add timing-only warnings about new command interpreters. No keystrokes or process command lines are read. These are alerts only. Input may already have occurred. Do not assume the machine can contain a hostile device.

## Verify a copy

```powershell
Get-FileHash -Algorithm SHA256 -LiteralPath .\SHA256SUMS
# Stop if the returned hash differs from your trusted reference.
Get-Content -LiteralPath .\SHA256SUMS | ForEach-Object {
  $expected,$relative = $_ -split '  ',2
  if ((Get-FileHash -LiteralPath $relative -Algorithm SHA256 -ErrorAction Stop).Hash -ne $expected) {throw "Mismatch in $relative"}
}
.\Ulti-Tool.exe --offline-test | Out-Null
$LASTEXITCODE
```

Exit 0 from the offline test means the bundled engine loaded current signatures and scanned one generated harmless temporary file. It does not scan a USB. The manifest is a transfer check. Its digest must come through a separate trusted channel. The launcher is unsigned.

## Refresh definitions from a connected computer

On the trusted connected project PC, start the normal desktop build in standard mode. Choose Portable ClamAV in Setup and Update signatures. Check the daily build date. From the project folder, generate a new private kit with the verified update.

```powershell
.\packaging\Offline.ps1 -Database "$env:LOCALAPPDATA\Driveglass\signatures"
```

The script creates a fresh folder and tests the copied engine and database on a harmless fixture before reporting success. Transfer that whole folder by trusted media. Exit the old version and verify the new folder before running it. Keep old folders separate. Use current databases and repeat before seven days pass. A stale or missing database is refused. Do not transfer definitions or tools from a device being examined. The private kit is not a public download.
