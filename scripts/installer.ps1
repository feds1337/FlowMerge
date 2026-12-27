# Build an x64 MSI without installing WiX or changing machine settings.
#requires -Version 7.3
param()
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $release = Get-Content -Raw desktop/release.json | ConvertFrom-Json
    $version = [version]$release.version
    if ($version.Major -gt 255 -or $version.Minor -gt 255 -or $version.Build -gt 65535) {
        throw 'Version exceeds MSI limits.'
    }
    if ((Get-Item dist/FlowMerge.exe).VersionInfo.FileVersion -ne "$version.0") {
        throw 'Build the matching desktop application first.'
    }
    $setup = New-Item -ItemType Directory -Force -Path dist\setup
    $zip = Join-Path $setup 'wix.zip'
    $hash = 'E1864FCA96756322EAA1D8AC64BB9EC2CA83ADCD25B2DA08126CAB8AD9C681F2'
    if (!(Test-Path -LiteralPath $zip)) {
        Invoke-WebRequest 'https://api.nuget.org/v3-flatcontainer/wixsharp.wix.bin/3.14.1/wixsharp.wix.bin.3.14.1.nupkg' -OutFile $zip -TimeoutSec 120
    }
    if ((Get-FileHash $zip).Hash -ne $hash) { throw 'Unexpected WiX archive.' }
    Expand-Archive $zip -DestinationPath "$setup\wix" -Force
    $tools = "$setup\wix\tools\bin"
    $worker = (Get-FileHash dist\FlowCore.exe).Hash.Substring(0,16)
    Add-Type -AssemblyName System.Drawing
    function New-WizardArt([string]$Name,[int]$Width,[int]$Height,[int]$DarkWidth) {
        $bmp = [Drawing.Bitmap]::new($Width,$Height,[Drawing.Imaging.PixelFormat]::Format24bppRgb)
        $g = [Drawing.Graphics]::FromImage($bmp)
        $ico = [Drawing.Icon]::new((Resolve-Path desktop\FlowMerge.ico).Path,256,256)
        $icon = $ico.ToBitmap()
        $font = [Drawing.Font]::new('Segoe UI Semibold',54,[Drawing.FontStyle]::Regular,[Drawing.GraphicsUnit]::Pixel)
        $format = [Drawing.StringFormat]::new()
        try {
            # Keep a light background underneath the native dark text on WiX maintenance pages.
            $g.Clear([Drawing.Color]::White)
            $g.TextRenderingHint = 'AntiAliasGridFit'
            $g.InterpolationMode = 'HighQualityBicubic'
            $g.PixelOffsetMode = 'HighQuality'
            $format.LineAlignment = 'Center'
            if ($DarkWidth) {
                $rect = [Drawing.Rectangle]::new(0,0,$DarkWidth,$Height)
                $g.SetClip($rect)
                $panel = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(14,14,14))
                try { $g.FillRectangle($panel,$rect) } finally { $panel.Dispose() }
                if ($DarkWidth -eq $Width) {
                    $g.DrawImage($icon,[Drawing.Rectangle]::new(60,57,116,116))
                    $title = [Drawing.RectangleF]::new(197,0,($Width-220),$Height)
                    $g.DrawString('FlowMerge',$font,[Drawing.Brushes]::White,$title,$format)
                } else {
                    $g.DrawImage($icon,[Drawing.Rectangle]::new(82,117,160,160))
                }
            } else {
                $g.DrawImage($icon,[Drawing.Rectangle]::new(890,22,72,72))
            }
            $bmp.Save("$setup\$Name.bmp",[Drawing.Imaging.ImageFormat]::Bmp)
        } finally {
            $format.Dispose()
            $font.Dispose()
            $icon.Dispose()
            $ico.Dispose()
            $g.Dispose()
            $bmp.Dispose()
        }
    }
    New-WizardArt header 1110 231 1110
    New-WizardArt side 986 624 325
    New-WizardArt banner 986 116 0
    & "$tools\candle.exe" -nologo -arch x64 "-dVersion=$version" "-dRepo=$($release.repo)" "-dWorker=$worker" -out "$setup\App.wixobj" scripts\FlowMerge.wxs
    if ($LASTEXITCODE) {throw 'MSI compilation failed.'}
    & "$tools\light.exe" -nologo -ext "$tools\WixUIExtension.dll" -cultures:en-us -spdb -out dist\FlowMerge-Setup-x64.msi "$setup\App.wixobj"
    if ($LASTEXITCODE) {throw 'MSI link or validation failed.'}
} finally { Pop-Location }
