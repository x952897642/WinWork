# Generates MSIX / TitleBar icon assets from a square master PNG.
# - Square outputs: uniform scale to COVER (center crop), never non-uniform stretch.
# - Wide / splash: gradient background + centered logo (uniform scale), never squash the artwork.
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path

$masterCandidates = @(
    (Join-Path $repoRoot 'assets\winwork-icon-master.png'),
    (Join-Path $env:USERPROFILE '.cursor\projects\f-WorkData-OCRTools\assets\winwork-icon-master.png')
)

$src = $masterCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $src) {
    Write-Error "Master icon not found. Place winwork-icon-master.png in repo assets."
}

$destDir = Join-Path $repoRoot 'src\OCRTools.App\Assets'
if (-not (Test-Path $destDir)) { New-Item -ItemType Directory -Path $destDir -Force | Out-Null }

Add-Type -AssemblyName System.Drawing

function Save-SquareCover([string]$outPath, [int]$size) {
    $img = [System.Drawing.Image]::FromFile($src)
    try {
        $sw = [double]$img.Width
        $sh = [double]$img.Height
        if ($sw -le 0 -or $sh -le 0) { throw "Invalid source size" }

        # UniformToFill: scale = max(dest/sw, dest/sh)
        $scale = [Math]::Max($size / $sw, $size / $sh)
        $nw = $sw * $scale
        $nh = $sh * $scale
        $x = ($size - $nw) / 2.0
        $y = ($size - $nh) / 2.0

        $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.Clear([System.Drawing.Color]::Transparent)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality

        $destRect = New-Object System.Drawing.Rectangle([int][Math]::Floor($x), [int][Math]::Floor($y), [int][Math]::Ceiling($nw), [int][Math]::Ceiling($nh))
        $g.DrawImage($img, $destRect, 0, 0, $sw, $sh, [System.Drawing.GraphicsUnit]::Pixel)
        $g.Dispose()
        $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
    }
    finally {
        $img.Dispose()
    }
}

function Save-WideCentered([string]$outPath, [int]$w, [int]$h, [double]$logoMaxHeightRatio) {
    $img = [System.Drawing.Image]::FromFile($src)
    try {
        $sw = [double]$img.Width
        $sh = [double]$img.Height
        $bmp = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

        $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
        $c1 = [System.Drawing.Color]::FromArgb(255, 15, 108, 189)
        $c2 = [System.Drawing.Color]::FromArgb(255, 12, 59, 110)
        $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $rect, $c1, $c2, [System.Drawing.Drawing2D.LinearGradientMode]::ForwardDiagonal)
        $g.FillRectangle($brush, 0, 0, $w, $h)
        $brush.Dispose()

        $maxH = $h * $logoMaxHeightRatio
        $maxW = $w * 0.72
        $scale = [Math]::Min($maxW / $sw, $maxH / $sh)
        $nw = [int][Math]::Round($sw * $scale)
        $nh = [int][Math]::Round($sh * $scale)
        $x = [int](($w - $nw) / 2)
        $y = [int](($h - $nh) / 2)
        $g.DrawImage($img, $x, $y, $nw, $nh)
        $g.Dispose()
        $bmp.Save($outPath, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
    }
    finally {
        $img.Dispose()
    }
}

Write-Host "Using master: $src"
Save-SquareCover (Join-Path $destDir 'Square44x44Logo.scale-200.png') 88
Save-SquareCover (Join-Path $destDir 'Square150x150Logo.scale-200.png') 300
Save-WideCentered (Join-Path $destDir 'Wide310x150Logo.scale-200.png') 620 300 0.78
Save-WideCentered (Join-Path $destDir 'SplashScreen.scale-200.png') 1240 600 0.42
Save-SquareCover (Join-Path $destDir 'StoreLogo.png') 100
Save-SquareCover (Join-Path $destDir 'LockScreenLogo.scale-200.png') 72
Save-SquareCover (Join-Path $destDir 'Square44x44Logo.targetsize-24_altform-unplated.png') 48
Save-SquareCover (Join-Path $destDir 'AppIcon.png') 256
Write-Host "Wrote assets to $destDir"
