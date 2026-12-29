param([switch]$Test,[switch]$Publish,[switch]$Clam)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$fx="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
[void][IO.Directory]::CreateDirectory("$PSScriptRoot\build\internal")
$flags=@('/nologo','/platform:x64','/optimize+','/codepage:65001','/r:System.Xaml.dll',"/r:$fx\WPF\WindowsBase.dll","/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll",'/resource:src\Main.xaml,Main.xaml')
$flags+='/resource:src\Storage.ps1,Storage.ps1'
$flags+='/resource:src\engine.sha256,engine.sha256'
$flags+='/r:System.IO.Compression.dll'
if(Test-Path -LiteralPath assets\favicon.ico){$flags+='/win32icon:assets\favicon.ico','/resource:assets\favicon.ico,UT.ico'}
$flags+='/resource:README.md,README.md','/resource:COVERAGE.md,COVERAGE.md','/resource:CHANGELOG.md,CHANGELOG.md'
$version="Ulti-Tool-"+(Get-Date -Format 'yyyyMMdd-HHmmss')+".exe"
$productVersion=[regex]::Match((Get-Content -Raw src\Version.cs),'Version="([\d.]+)"').Groups[1].Value
if (!$productVersion -or !(Select-String -LiteralPath CHANGELOG.md -SimpleMatch "## $productVersion " -Quiet)) {throw 'Add release notes in CHANGELOG.md for the current version.'}
& "$fx\csc.exe" @flags /target:winexe "/out:build\internal\$version" src\*.cs
if($LASTEXITCODE){throw 'Build failed'}
Write-Output "Candidate $productVersion in build\internal\$version"
if($Test -or $Publish -or $Clam) {
 & "$fx\csc.exe" @flags /target:exe /main:Driveglass.Tests /out:build\internal\Tests.exe src\*.cs tests\*.cs
 if($LASTEXITCODE){throw 'Tests failed to compile'}
 $options=@()
 if($Clam){$options+='--clam'}
 & .\build\internal\Tests.exe @options
 if($LASTEXITCODE){throw 'Tests failed'}
 $parseErrors=$null
 [void][Management.Automation.Language.Parser]::ParseFile("$PWD\src\Storage.ps1",[ref]$null,[ref]$parseErrors)
 if($parseErrors.Count){throw $parseErrors[0].Message}
 Push-Location build
 try {
  & ".\internal\$version" --smoke-test | Out-Null
  if($LASTEXITCODE){throw 'Candidate smoke test failed'}
 } finally { Pop-Location }
 if($Publish){ & .\packaging\Publish.ps1 -Release $version }
}
