[CmdletBinding()]
param([string]$Destination = (Join-Path $PSScriptRoot 'bin'))
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw 'The .NET Framework 4.8 compiler is required.' }
$dest = [IO.Directory]::CreateDirectory($Destination).FullName
$file = Join-Path $dest 'Codex Usage.exe'
. (Join-Path $PSScriptRoot 'Fonts.ps1')
$fontPack = Join-Path $dest ("usage-fonts-" + [Guid]::NewGuid().ToString('N') + '.resources')
$references = @('/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Xaml.dll',
                "/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\WindowsBase.dll")
Push-Location -LiteralPath $PSScriptRoot
try {
    New-OverlayFontResource -Destination $fontPack
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /debug- /codepage:65001 "/out:$file" /win32manifest:app.manifest /win32icon:usage.ico /resource:usage.ico,usage.ico /resource:Panel.xaml,Panel.xaml "/resource:$fontPack,Codex Usage.g.resources" @references Meter.cs Source.cs LiveMeter.cs HermesDb.cs HermesLog.cs HermesUsage.cs HermesSource.cs Dashboard.cs TrayCard.cs TrayPreview.cs StrawberryTray.cs Overlay.cs
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    Get-Item -LiteralPath $file | Select-Object FullName,Length
} finally {
    if (Test-Path -LiteralPath $fontPack) { Remove-Item -LiteralPath $fontPack -Force }
    Pop-Location
}
