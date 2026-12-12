[CmdletBinding()]
param([switch]$UseExistingBuild)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$dist = Join-Path $root 'dist'
$exe = Join-Path $root 'bin\Codex Usage.exe'
$archive = Join-Path $dist 'Codex-Usage-Windows-x64.zip'
$checksums = Join-Path $dist 'SHA256SUMS.txt'

& (Join-Path $root 'Test.ps1')
if (-not $UseExistingBuild) {
    & (Join-Path $root 'Build.ps1')
}

$version = (Get-Item -LiteralPath $exe).VersionInfo.FileVersion
if ($version -ne '1.2.0.0') { throw "Expected a 1.2.0 build, found $version." }
[void][IO.Directory]::CreateDirectory($dist)
$members = @($exe, (Join-Path $root 'START-HERE.txt'), (Join-Path $root 'Fonts\OFL.txt'))
Compress-Archive -LiteralPath $members -DestinationPath $archive -CompressionLevel Optimal -Force

$archiveHash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
$exeHash = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
$lines = @("$archiveHash  Codex-Usage-Windows-x64.zip", "$exeHash  Codex Usage.exe")
Set-Content -LiteralPath $checksums -Value $lines -Encoding Ascii
Get-Item -LiteralPath $archive,$checksums | Select-Object FullName,Length
