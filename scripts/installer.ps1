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
        $font = [Drawing.Font]::new('Segoe UI',48,[Drawing.FontStyle]::Bold,[Drawing.GraphicsUnit]::Pixel)
        try {
            $g.Clear([Drawing.Color]::White)
            $g.SmoothingMode = 'AntiAlias'
            $g.InterpolationMode = 'HighQualityBicubic'
            if ($DarkWidth) {
                $rect = [Drawing.Rectangle]::new(0,0,$DarkWidth,$Height)
                $g.SetClip($rect)
                $bg = [Drawing.Drawing2D.LinearGradientBrush]::new($rect,[Drawing.Color]::FromArgb(15,20,32),[Drawing.Color]::FromArgb(28,40,53),32)
                $g.FillRectangle($bg,$rect)
                $bg.Dispose()
                foreach ($n in 0..38) {
                    $wide = $DarkWidth -eq $Width
                    $left = if ($wide) {430} else {-230}
                    $top = if ($wide) {-50} else {190}
                    $pen = [Drawing.Pen]::new([Drawing.Color]::FromArgb(120,100,227,191),1.4)
                    $g.DrawBezier($pen,$left,($top+236+$n),($left+265),($top+130-$n*4),($left+339),($top+220+$n*3),($left+766),($top+63-$n))
                    $pen.Color = [Drawing.Color]::FromArgb(114,150,136,255)
                    $g.DrawBezier($pen,$left,($top+231-$n),($left+299),($top+247-$n*4),($left+360),($top+20+$n*4),($left+795),($top+179-$n))
                    $pen.Dispose()
                }
                if ($wide) {
                    $g.DrawIcon($ico,[Drawing.Rectangle]::new(61,51,120,120))
                    $g.DrawString('FlowMerge',$font,[Drawing.Brushes]::White,204,79)
                } else {
                    $g.DrawIcon($ico,[Drawing.Rectangle]::new(68,103,180,180))
                }
            } else {
                $g.DrawIcon($ico,[Drawing.Rectangle]::new(890,22,72,72))
            }
            $bmp.Save("$setup\$Name.bmp",[Drawing.Imaging.ImageFormat]::Bmp)
        } finally { $font.Dispose(); $ico.Dispose(); $g.Dispose(); $bmp.Dispose() }
    }
    New-WizardArt header 1110 231 1110
    New-WizardArt side 986 624 325
    New-WizardArt banner 986 116 0
    & "$tools\candle.exe" -nologo -arch x64 "-dVersion=$version" "-dRepo=$($release.repo)" "-dWorker=$worker" -out "$setup\App.wixobj" scripts\FlowMerge.wxs
    if ($LASTEXITCODE) {throw 'MSI compilation failed.'}
    & "$tools\light.exe" -nologo -ext "$tools\WixUIExtension.dll" -cultures:en-us -spdb -out dist\FlowMerge-Setup-x64.msi "$setup\App.wixobj"
    if ($LASTEXITCODE) {throw 'MSI link or validation failed.'}
} finally { Pop-Location }
