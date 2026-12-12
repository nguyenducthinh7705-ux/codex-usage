function New-OverlayFontResource {
    param([Parameter(Mandatory=$true)][string]$Destination)
    $writer = [System.Resources.ResourceWriter]::new($Destination)
    try {
        foreach ($file in @('Nunito-Bold.ttf','Nunito-Black.ttf','OFL.txt')) {
            $inputPath = Join-Path (Join-Path $PSScriptRoot 'Fonts') $file
            $stream = [IO.File]::OpenRead($inputPath)
            $writer.AddResource('fonts/' + $file.ToLowerInvariant(),$stream,$true)
        }
        $writer.Generate()
    } finally { $writer.Dispose() }
}
