#Requires -Version 5.1
param(
    [string]$OutputPath = "src/SoulOptimizer.App/Assets/SoulOptimizer.ico"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing

function New-IconPngBytes {
    param([int]$Size)
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.Clear([System.Drawing.Color]::Transparent)
        $s = [float]$Size
        $pad = $s * 0.06
        $rad = $s * 0.22
        $d = $rad * 2.0
        $bgPath = New-Object System.Drawing.Drawing2D.GraphicsPath
        $bgPath.AddArc($pad, $pad, $d, $d, 180, 90)
        $bgPath.AddArc($s - $pad - $d, $pad, $d, $d, 270, 90)
        $bgPath.AddArc($s - $pad - $d, $s - $pad - $d, $d, $d, 0, 90)
        $bgPath.AddArc($pad, $s - $pad - $d, $d, $d, 90, 90)
        $bgPath.CloseFigure()

        $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            (New-Object System.Drawing.PointF(0, 0)),
            (New-Object System.Drawing.PointF($s, $s)),
            [System.Drawing.Color]::FromArgb(255, 22, 38, 30),
            [System.Drawing.Color]::FromArgb(255, 17, 19, 20)
        )
        $g.FillPath($bgBrush, $bgPath)
        $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 34, 197, 94), [Math]::Max(1.0, $s * 0.045))
        $g.DrawPath($borderPen, $bgPath)

        $boltPts = [System.Drawing.PointF[]]@(
            (New-Object System.Drawing.PointF(($s * 0.56), ($s * 0.23))),
            (New-Object System.Drawing.PointF(($s * 0.34), ($s * 0.54))),
            (New-Object System.Drawing.PointF(($s * 0.49), ($s * 0.54))),
            (New-Object System.Drawing.PointF(($s * 0.43), ($s * 0.78))),
            (New-Object System.Drawing.PointF(($s * 0.67), ($s * 0.45))),
            (New-Object System.Drawing.PointF(($s * 0.52), ($s * 0.45)))
        )
        $boltBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 52, 211, 120))
        $g.FillPolygon($boltBrush, $boltPts)

        $ms = New-Object System.IO.MemoryStream
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        return $ms.ToArray()
    }
    finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

$sizes = @(16, 32, 48, 64, 128, 256)
$frames = foreach ($sz in $sizes) { [PSCustomObject]@{ Size = $sz; Bytes = (New-IconPngBytes -Size $sz) } }

$targetDir = Split-Path -Parent $OutputPath
if (-not [string]::IsNullOrWhiteSpace($targetDir) -and -not (Test-Path $targetDir)) {
    New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
}

$fs = [System.IO.File]::Create($OutputPath)
$bw = New-Object System.IO.BinaryWriter($fs)
try {
    $bw.Write([uint16]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]$frames.Count)
    $offset = 6 + (16 * $frames.Count)
    foreach ($f in $frames) {
        $dim = if ($f.Size -ge 256) { [byte]0 } else { [byte]$f.Size }
        $bw.Write($dim); $bw.Write($dim); $bw.Write([byte]0); $bw.Write([byte]0)
        $bw.Write([uint16]1); $bw.Write([uint16]32)
        $bw.Write([uint32]$f.Bytes.Length); $bw.Write([uint32]$offset)
        $offset += $f.Bytes.Length
    }
    foreach ($f in $frames) { $bw.Write($f.Bytes) }
}
finally {
    $bw.Dispose()
    $fs.Dispose()
}
Write-Host "Generated icon: $OutputPath" -ForegroundColor Green
