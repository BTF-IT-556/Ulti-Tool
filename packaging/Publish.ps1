param([Parameter(Mandatory=$true)][string]$Release)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
if ($Release -notmatch '^Ulti-Tool-[0-9]{8}-[0-9]{6}\.exe$') {throw 'Invalid release name.'}
$hash=(Get-FileHash -LiteralPath "build\internal\$Release" -Algorithm SHA256).Hash
[void][IO.Directory]::CreateDirectory("$PWD\build\internal")
Set-Content -LiteralPath build\internal\release.txt -Value "$Release|$hash" -Encoding ascii
$icon=@()
if(Test-Path -LiteralPath assets\favicon.ico){$icon+='/win32icon:assets\favicon.ico'}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" @icon /nologo /target:winexe /platform:x64 /codepage:65001 /out:build\internal\Launcher.exe /resource:build\internal\release.txt,release.txt packaging\Launcher.cs src\Version.cs
if ($LASTEXITCODE){throw 'Launcher build failed'}
Copy-Item -LiteralPath build\internal\Launcher.exe -Destination 'Ulti-Tool.exe' -Force
& '.\Ulti-Tool.exe' --smoke-test | Out-Null
if ($LASTEXITCODE){throw 'Launcher smoke test failed'}
Write-Output "Verified Ulti-Tool.exe -> $Release"
if(Test-Path -LiteralPath 'MiniTool Plus.exe') {
 try {
  $previous=Get-Item -LiteralPath 'MiniTool Plus.exe' -Force
  $previous.Attributes=$previous.Attributes -band (-bnot [IO.FileAttributes]::Hidden)
  Copy-Item -LiteralPath build\internal\Launcher.exe -Destination 'MiniTool Plus.exe' -Force
  $previous.Attributes=$previous.Attributes -bor [IO.FileAttributes]::Hidden
 } catch {Write-Warning 'Earlier compatibility launcher still in use.'}
}
