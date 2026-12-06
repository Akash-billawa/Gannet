Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

if ([string]::IsNullOrWhiteSpace($PSScriptRoot)) {
    throw 'PSScriptRoot is empty. Execute this script via pwsh -File.'
}

$repoRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$lightLogoPath = Join-Path $repoRoot 'src\Gannet.Shell\gannet-logo-light.png'
$darkLogoPath = Join-Path $repoRoot 'src\Gannet.Shell\gannet-logo.png'
$resRoot = Join-Path $repoRoot 'android-app\android\app\src\main\res'

foreach ($requiredFile in @($lightLogoPath, $darkLogoPath)) {
    if (-not (Test-Path -LiteralPath $requiredFile -PathType Leaf)) {
        throw "Required source logo not found: $requiredFile"
    }
}

function Ensure-Directory {
    param([Parameter(Mandatory)][string]$Path)
    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        New-Item -ItemType Directory -Path $Path -Force | Out-Null
    }
}

function Write-Utf8NoBom {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Content
    )
    Ensure-Directory -Path (Split-Path -Parent $Path)
    $utf8NoBom = [System.Text.UTF8Encoding]::new($false)
    [System.IO.File]::WriteAllText($Path, $Content, $utf8NoBom)
}

function Save-ResizedPng {
    param(
        [Parameter(Mandatory)][System.Drawing.Bitmap]$Source,
        [Parameter(Mandatory)][int]$Size,
        [Parameter(Mandatory)][string]$OutPath
    )
    Ensure-Directory -Path (Split-Path -Parent $OutPath)
    $dest = [System.Drawing.Bitmap]::new($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dest)
    $attrs = [System.Drawing.Imaging.ImageAttributes]::new()
    try {
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $attrs.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)
        $destRect = [System.Drawing.Rectangle]::new(0, 0, $Size, $Size)
        $g.DrawImage($Source, $destRect, 0, 0, $Source.Width, $Source.Height, [System.Drawing.GraphicsUnit]::Pixel, $attrs)
        $dest.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $attrs.Dispose()
        $g.Dispose()
        $dest.Dispose()
    }
}

function Extract-CroppedBird {
    param(
        [Parameter(Mandatory)][System.Drawing.Bitmap]$Source,
        [Parameter(Mandatory)][ValidateSet('Light', 'Dark')][string]$Mode
    )
    $w = $Source.Width
    $h = $Source.Height
    $extracted = [System.Drawing.Bitmap]::new($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)

    $minX = $w
    $minY = $h
    $maxX = -1
    $maxY = -1

    try {
        for ($y = 0; $y -lt $h; $y++) {
            for ($x = 0; $x -lt $w; $x++) {
                if (($x -lt 8) -or ($y -lt 8) -or ($x -ge ($w - 8)) -or ($y -ge ($h - 8))) {
                    $extracted.SetPixel($x, $y, [System.Drawing.Color]::FromArgb(0, 0, 0, 0))
                    continue
                }

                $px = $Source.GetPixel($x, $y)
                if ($px.A -lt 128) {
                    $extracted.SetPixel($x, $y, [System.Drawing.Color]::FromArgb(0, 0, 0, 0))
                    continue
                }

                $lum = [int][Math]::Floor((299 * [int]$px.R + 587 * [int]$px.G + 114 * [int]$px.B) / 1000)
                if ($Mode -eq 'Dark') {
                    if ($lum -le 80) {
                        $alpha = 0
                    } else {
                        $alpha = [Math]::Min(255, [int](($lum - 80) * 255 / 175))
                    }
                } else {
                    if ($lum -ge 200) {
                        $alpha = 0
                    } else {
                        $alpha = [Math]::Min(255, [int]((200 - $lum) * 255 / 200))
                    }
                }

                if ($alpha -eq 0) {
                    $extracted.SetPixel($x, $y, [System.Drawing.Color]::FromArgb(0, 0, 0, 0))
                } else {
                    $extracted.SetPixel($x, $y, [System.Drawing.Color]::FromArgb($alpha, $px.R, $px.G, $px.B))
                    if ($alpha -gt 10) {
                        if ($x -lt $minX) { $minX = $x }
                        if ($y -lt $minY) { $minY = $y }
                        if ($x -gt $maxX) { $maxX = $x }
                        if ($y -gt $maxY) { $maxY = $y }
                    }
                }
            }
        }

        if ($maxX -lt $minX -or $maxY -lt $minY) {
            throw "Bird extraction for $Mode mode yielded no pixels with alpha > 10."
        }

        $cropRect = [System.Drawing.Rectangle]::new($minX, $minY, ($maxX - $minX + 1), ($maxY - $minY + 1))
        return $extracted.Clone($cropRect, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    }
    finally {
        $extracted.Dispose()
    }
}

function Save-AdaptiveForegroundPng {
    param(
        [Parameter(Mandatory)][System.Drawing.Bitmap]$CroppedBird,
        [Parameter(Mandatory)][int]$CanvasSize,
        [Parameter(Mandatory)][string]$OutPath
    )
    Ensure-Directory -Path (Split-Path -Parent $OutPath)
    $safeDim = $CanvasSize * 0.66
    $scale = [Math]::Min($safeDim / $CroppedBird.Width, $safeDim / $CroppedBird.Height)
    $drawW = [float]($CroppedBird.Width * $scale)
    $drawH = [float]($CroppedBird.Height * $scale)
    $drawX = [float](($CanvasSize - $drawW) / 2.0)
    $drawY = [float](($CanvasSize - $drawH) / 2.0)

    $dest = [System.Drawing.Bitmap]::new($CanvasSize, $CanvasSize, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($dest)
    $attrs = [System.Drawing.Imaging.ImageAttributes]::new()
    try {
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceOver
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $attrs.SetWrapMode([System.Drawing.Drawing2D.WrapMode]::TileFlipXY)
        $destPoints = [System.Drawing.PointF[]]@(
            [System.Drawing.PointF]::new($drawX, $drawY),
            [System.Drawing.PointF]::new($drawX + $drawW, $drawY),
            [System.Drawing.PointF]::new($drawX, $drawY + $drawH)
        )
        $srcRect = [System.Drawing.RectangleF]::new(0, 0, [float]$CroppedBird.Width, [float]$CroppedBird.Height)
        $g.DrawImage($CroppedBird, $destPoints, $srcRect, [System.Drawing.GraphicsUnit]::Pixel, $attrs)
        $dest.Save($OutPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $attrs.Dispose()
        $g.Dispose()
        $dest.Dispose()
    }
}

function Sample-BackgroundHex {
    param(
        [Parameter(Mandatory)][System.Drawing.Bitmap]$Source,
        [Parameter(Mandatory)][ValidateSet('Light', 'Dark')][string]$Mode
    )
    $w = $Source.Width
    $h = $Source.Height
    [long]$sumR = 0
    [long]$sumG = 0
    [long]$sumB = 0
    [long]$count = 0

    for ($y = 0; $y -lt $h; $y++) {
        for ($x = 0; $x -lt $w; $x++) {
            $distToEdge = [Math]::Min(
                [Math]::Min($x, $w - 1 - $x),
                [Math]::Min($y, $h - 1 - $y)
            )
            if (($distToEdge -lt 8) -or ($distToEdge -gt 14)) { continue }

            $px = $Source.GetPixel($x, $y)
            if ($px.A -le 200) { continue }

            $lum = [int][Math]::Floor((299 * [int]$px.R + 587 * [int]$px.G + 114 * [int]$px.B) / 1000)
            if ($Mode -eq 'Dark') {
                if ($lum -ge 100) { continue }
            } else {
                if ($lum -le 200) { continue }
            }

            $sumR += [long]$px.R
            $sumG += [long]$px.G
            $sumB += [long]$px.B
            $count++
        }
    }

    if ($count -eq 0) {
        throw "No perimeter background pixels matched sampling filter for $Mode logo."
    }

    $avgR = [Math]::Max(0, [Math]::Min(255, [int][Math]::Round($sumR / $count)))
    $avgG = [Math]::Max(0, [Math]::Min(255, [int][Math]::Round($sumG / $count)))
    $avgB = [Math]::Max(0, [Math]::Min(255, [int][Math]::Round($sumB / $count)))
    return ('#{0:X2}{1:X2}{2:X2}' -f $avgR, $avgG, $avgB)
}

$densities = @(
    @{ Name = 'mdpi';    Legacy = 48;  Adaptive = 108 },
    @{ Name = 'hdpi';    Legacy = 72;  Adaptive = 162 },
    @{ Name = 'xhdpi';   Legacy = 96;  Adaptive = 216 },
    @{ Name = 'xxhdpi';  Legacy = 144; Adaptive = 324 },
    @{ Name = 'xxxhdpi'; Legacy = 192; Adaptive = 432 }
)

$generatedFiles = [System.Collections.Generic.List[string]]::new()

$lightBitmap = [System.Drawing.Bitmap]::new($lightLogoPath)
$darkBitmap = [System.Drawing.Bitmap]::new($darkLogoPath)
$lightBird = $null
$darkBird = $null

try {
    $lightBird = Extract-CroppedBird -Source $lightBitmap -Mode 'Light'
    $darkBird = Extract-CroppedBird -Source $darkBitmap -Mode 'Dark'

    if ($lightBird.Width -ge ($lightBitmap.Width - 32) -or $lightBird.Height -ge ($lightBitmap.Height - 32)) {
        throw "Light bird crop is not tight: $($lightBird.Width)x$($lightBird.Height) from $($lightBitmap.Width)x$($lightBitmap.Height)."
    }
    if ($darkBird.Width -ge ($darkBitmap.Width - 32) -or $darkBird.Height -ge ($darkBitmap.Height - 32)) {
        throw "Dark bird crop is not tight: $($darkBird.Width)x$($darkBird.Height) from $($darkBitmap.Width)x$($darkBitmap.Height)."
    }

    $lightBgHex = Sample-BackgroundHex -Source $lightBitmap -Mode 'Light'
    $darkBgHex = Sample-BackgroundHex -Source $darkBitmap -Mode 'Dark'

    foreach ($d in $densities) {
        $densityName = [string]$d['Name']
        $legacySize = [int]$d['Legacy']
        $adaptiveSize = [int]$d['Adaptive']

        $lightLegacyPath = Join-Path $resRoot ("mipmap-$densityName\ic_launcher.png")
        Save-ResizedPng -Source $lightBitmap -Size $legacySize -OutPath $lightLegacyPath
        $generatedFiles.Add("$lightLegacyPath (${legacySize}x${legacySize})")

        $darkLegacyPath = Join-Path $resRoot ("mipmap-night-$densityName\ic_launcher.png")
        Save-ResizedPng -Source $darkBitmap -Size $legacySize -OutPath $darkLegacyPath
        $generatedFiles.Add("$darkLegacyPath (${legacySize}x${legacySize})")

        $lightFgPath = Join-Path $resRoot ("mipmap-$densityName\ic_launcher_foreground.png")
        Save-AdaptiveForegroundPng -CroppedBird $lightBird -CanvasSize $adaptiveSize -OutPath $lightFgPath
        $generatedFiles.Add("$lightFgPath (${adaptiveSize}x${adaptiveSize})")

        $darkFgPath = Join-Path $resRoot ("mipmap-night-$densityName\ic_launcher_foreground.png")
        Save-AdaptiveForegroundPng -CroppedBird $darkBird -CanvasSize $adaptiveSize -OutPath $darkFgPath
        $generatedFiles.Add("$darkFgPath (${adaptiveSize}x${adaptiveSize})")
    }

    $lightBgXmlPath = Join-Path $resRoot 'values\ic_launcher_background.xml'
    $lightBgXml = @"
<?xml version="1.0" encoding="utf-8"?>
<resources>
    <color name="ic_launcher_background">$lightBgHex</color>
</resources>
"@
    Write-Utf8NoBom -Path $lightBgXmlPath -Content $lightBgXml
    $generatedFiles.Add("$lightBgXmlPath ($lightBgHex)")

    $darkBgXmlPath = Join-Path $resRoot 'values-night\ic_launcher_background.xml'
    $darkBgXml = @"
<?xml version="1.0" encoding="utf-8"?>
<resources>
    <color name="ic_launcher_background">$darkBgHex</color>
</resources>
"@
    Write-Utf8NoBom -Path $darkBgXmlPath -Content $darkBgXml
    $generatedFiles.Add("$darkBgXmlPath ($darkBgHex)")

    $adaptiveV26XmlPath = Join-Path $resRoot 'mipmap-anydpi-v26\ic_launcher.xml'
    $adaptiveV26Xml = @"
<?xml version="1.0" encoding="utf-8"?>
<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">
    <background android:drawable="@color/ic_launcher_background" />
    <foreground android:drawable="@mipmap/ic_launcher_foreground" />
</adaptive-icon>
"@
    Write-Utf8NoBom -Path $adaptiveV26XmlPath -Content $adaptiveV26Xml
    $generatedFiles.Add("$adaptiveV26XmlPath (adaptive-icon)")

    $adaptiveV33XmlPath = Join-Path $resRoot 'mipmap-anydpi-v33\ic_launcher.xml'
    $adaptiveV33Xml = @"
<?xml version="1.0" encoding="utf-8"?>
<adaptive-icon xmlns:android="http://schemas.android.com/apk/res/android">
    <background android:drawable="@color/ic_launcher_background" />
    <foreground android:drawable="@mipmap/ic_launcher_foreground" />
    <monochrome android:drawable="@mipmap/ic_launcher_foreground" />
</adaptive-icon>
"@
    Write-Utf8NoBom -Path $adaptiveV33XmlPath -Content $adaptiveV33Xml
    $generatedFiles.Add("$adaptiveV33XmlPath (adaptive-icon)")

    Write-Output "Cropped light bird: $($lightBird.Width)x$($lightBird.Height) (source: $($lightBitmap.Width)x$($lightBitmap.Height))"
    Write-Output "Cropped dark bird: $($darkBird.Width)x$($darkBird.Height) (source: $($darkBitmap.Width)x$($darkBitmap.Height))"
    Write-Output "Tight-crop assertions: PASSED"
    Write-Output "Light background color: $lightBgHex"
    Write-Output "Dark background color: $darkBgHex"
    Write-Output "Generated $($generatedFiles.Count) files:"
    foreach ($entry in $generatedFiles) {
        Write-Output "  $entry"
    }
}
finally {
    if ($null -ne $lightBird) { $lightBird.Dispose() }
    if ($null -ne $darkBird) { $darkBird.Dispose() }
    $lightBitmap.Dispose()
    $darkBitmap.Dispose()
}
