# Creates a new PRIVATE folder. Only a prepared, validated local build can be packaged.
param([string]$Database='build\signatures')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
if(([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Package and test in a standard session.'}
$release,$hash=(Get-Content -LiteralPath build\internal\release.txt).Split('|')
if ($release -notmatch '^Ulti-Tool-\d{8}-\d{6}\.exe$' -or (Get-FileHash -LiteralPath "build\internal\$release").Hash -ne $hash){throw 'Run the tested publish step first.'}
$version=(Get-Item -LiteralPath 'Ulti-Tool.exe').VersionInfo.ProductVersion
$kit="$PWD\portable\Ulti-Tool Offline $version"
if(Test-Path -LiteralPath $kit){$kit+=" "+(Get-Date -Format 'HHmmss')}
$runtime='build\engine\clamav-1.5.5.win.x64'
foreach($sub in @('build\internal','build\signatures',"$runtime\certs")){[void][IO.Directory]::CreateDirectory("$kit\$sub")}
Copy-Item -LiteralPath 'Ulti-Tool.exe','README.md','CHANGELOG.md','COVERAGE.md','THIRD_PARTY.md','LICENSE','TERMS.md','OFFLINE.md' -Destination $kit
Copy-Item -LiteralPath "build\internal\$release" -Destination "$kit\build\internal"
Set-Content -LiteralPath "$kit\build\offline.flag" -Encoding ascii -Value 'Offline USB workstation'
foreach($line in Get-Content -LiteralPath src\engine.sha256){
 $expected,$name=$line.Split(' ')
 if($name.EndsWith('.exe') -and $name -notin 'clamscan.exe','freshclam.exe'){continue}
 if((Get-FileHash -LiteralPath "$runtime\$name").Hash -ne $expected){throw "Unexpected $name"}
 Copy-Item -LiteralPath "$runtime\$name" -Destination "$kit\$runtime\$name"
}
Copy-Item -LiteralPath "$runtime\COPYING","$runtime\COPYING.txt","$runtime\README.md" -Destination "$kit\$runtime" -Recurse
foreach($file in Get-ChildItem -LiteralPath $Database -File){
 if($file.Name -match '^(main|daily|bytecode)(\.cvd|\.cld|-\d+\.cvd\.sign)$'){Copy-Item -LiteralPath $file.FullName -Destination "$kit\build\signatures"}
}
& "$kit\Ulti-Tool.exe" --smoke-test | Out-Null
if($LASTEXITCODE){throw 'Packaged launcher failed'}
& "$kit\Ulti-Tool.exe" --offline-test | Out-Null
if($LASTEXITCODE){throw 'Portable engine or definitions failed the isolated fixture check'}
$manifest=foreach($item in Get-ChildItem -LiteralPath $kit -File -Recurse){
 if($item.Name -ne 'preview.png'){ '{0}  {1}' -f (Get-FileHash -LiteralPath $item.FullName).Hash,$item.FullName.Substring($kit.Length+1) }
}
Set-Content -LiteralPath "$kit\SHA256SUMS" -Encoding utf8 -Value $manifest
Write-Output "Verified offline folder $kit"
Write-Output "Manifest SHA256 $((Get-FileHash -LiteralPath "$kit\SHA256SUMS").Hash)"
