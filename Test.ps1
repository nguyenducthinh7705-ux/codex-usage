[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$fx = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fx 'csc.exe'
$references = @('/r:System.Web.Extensions.dll','/r:System.Windows.Forms.dll','/r:System.Drawing.dll','/r:System.Xaml.dll',
                "/r:$fx\WPF\PresentationCore.dll","/r:$fx\WPF\PresentationFramework.dll","/r:$fx\WPF\WindowsBase.dll")
Push-Location -LiteralPath $PSScriptRoot
try {
    [void][IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot 'work'))
    . (Join-Path $PSScriptRoot 'Fonts.ps1')
    New-OverlayFontResource -Destination (Join-Path $PSScriptRoot 'work\WindowTests.g.resources')
    & $csc /nologo /optimize+ /platform:x64 /out:work\MeterTests.exe @references Meter.cs Source.cs LiveMeter.cs HermesDb.cs HermesLog.cs HermesUsage.cs HermesSource.cs Tests\MeterTests.cs
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the meter test.' }
    & .\work\MeterTests.exe
    if ($LASTEXITCODE -ne 0) { throw 'Meter test failed.' }
    & $csc /nologo /optimize+ /platform:x64 /out:work\HermesTests.exe @references Meter.cs Source.cs LiveMeter.cs HermesDb.cs HermesLog.cs HermesUsage.cs HermesSource.cs Tests\HermesTests.cs
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the Hermes test.' }
    & .\work\HermesTests.exe
    if ($LASTEXITCODE -ne 0) { throw 'Hermes test failed.' }
    & $csc /nologo /optimize+ /main:WindowTests /platform:x64 /out:work\WindowTests.exe /win32manifest:app.manifest /resource:usage.ico,usage.ico /resource:Panel.xaml,Panel.xaml /resource:work\WindowTests.g.resources,WindowTests.g.resources @references Meter.cs Source.cs LiveMeter.cs HermesDb.cs HermesLog.cs HermesUsage.cs HermesSource.cs Dashboard.cs TrayCard.cs TrayPreview.cs StrawberryTray.cs Overlay.cs Tests\WindowTests.cs
    if ($LASTEXITCODE -ne 0) { throw 'Could not compile the window test.' }
    & .\work\WindowTests.exe
    if ($LASTEXITCODE -ne 0) { throw 'Window test failed.' }
} finally { Pop-Location }
