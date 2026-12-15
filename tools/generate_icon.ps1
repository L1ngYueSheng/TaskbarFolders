$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing

$outDir = Join-Path (Split-Path $PSScriptRoot -Parent) "assets"
if (-not (Test-Path $outDir)) {
    New-Item -ItemType Directory -Force -Path $outDir | Out-Null
}
$outIco = Join-Path $outDir "app.ico"

function New-RoundedRectPath {
    param(
        [float]$X,
        [float]$Y,
        [float]$Width,
        [float]$Height,
        [float]$Radius
    )
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [Math]::Min([Math]::Min($Width, $Height), $Radius * 2.0)
    if ($d -le 0.5) {
        $path.AddRectangle((New-Object System.Drawing.RectangleF($X, $Y, $Width, $Height)))
        return $path
    }
    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $Width - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $Width - $d, $Y + $Height - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $Height - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-FolderIconBitmap {
    param([int]$Size)
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        [float]$s = [float]$Size
        [float]$pad = $s * 0.08
        [float]$w = $s - ($pad * 2.0)

        # Back folder tab + body
        [float]$tabW = $w * 0.44
        [float]$backTop = $s * 0.16
        [float]$backH = $s * 0.68
        [float]$rBack = [Math]::Max([float]1.5, $s * 0.09)

        $backPath = New-Object System.Drawing.Drawing2D.GraphicsPath
        [float]$tabArc = [Math]::Max([float]2.0, $rBack * 1.4)
        $backPath.AddArc($pad, $backTop, $tabArc, $tabArc, 180, 90)
        $backPath.AddLine($pad + ($tabArc / 2.0), $backTop, $pad + $tabW - ($tabArc / 2.0), $backTop)
        $backPath.AddArc($pad + $tabW - $tabArc, $backTop, $tabArc, $tabArc, 270, 60)
        $backPath.AddLine($pad + $tabW + ($s * 0.06), $backTop + ($s * 0.10), $pad + $w - $rBack, $backTop + ($s * 0.10))
        $backPath.AddArc($pad + $w - ($rBack * 2.0), $backTop + ($s * 0.10), $rBack * 2.0, $rBack * 2.0, 270, 90)
        $backPath.AddArc($pad + $w - ($rBack * 2.0), $backTop + $backH - ($rBack * 2.0), $rBack * 2.0, $rBack * 2.0, 0, 90)
        $backPath.AddArc($pad, $backTop + $backH - ($rBack * 2.0), $rBack * 2.0, $rBack * 2.0, 90, 90)
        $backPath.CloseFigure()

        $backRect = New-Object System.Drawing.RectangleF($pad, $backTop, $w, $backH)
        $backBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $backRect,
            [System.Drawing.Color]::FromArgb(245, 174, 34),
            [System.Drawing.Color]::FromArgb(217, 129, 12),
            [float]90.0
        )
        try {
            $g.FillPath($backBrush, $backPath)
        }
        finally {
            $backBrush.Dispose()
            $backPath.Dispose()
        }

        # Subtle inner document sheet peek
        [float]$sheetX = $pad + ($w * 0.08)
        [float]$sheetY = $backTop + ($s * 0.14)
        [float]$sheetW = $w * 0.84
        [float]$sheetH = $s * 0.24
        $sheetPath = New-RoundedRectPath -X $sheetX -Y $sheetY -Width $sheetW -Height $sheetH -Radius ([Math]::Max([float]1.0, $s * 0.04))
        $sheetBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(235, 255, 249, 232))
        try {
            $g.FillPath($sheetBrush, $sheetPath)
        }
        finally {
            $sheetBrush.Dispose()
            $sheetPath.Dispose()
        }

        # Front golden-amber folder flap
        [float]$frontY = $s * 0.34
        [float]$frontH = $s * 0.50
        [float]$rFront = [Math]::Max([float]1.5, $s * 0.09)
        $frontRect = New-Object System.Drawing.RectangleF($pad, $frontY, $w, $frontH)
        $frontPath = New-RoundedRectPath -X $pad -Y $frontY -Width $w -Height $frontH -Radius $rFront
        $frontBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            $frontRect,
            [System.Drawing.Color]::FromArgb(255, 214, 86),
            [System.Drawing.Color]::FromArgb(242, 160, 20),
            [float]90.0
        )
        $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(140, 180, 102, 8), [Math]::Max([float]1.0, $s * 0.025))
        try {
            $g.FillPath($frontBrush, $frontPath)
            $g.DrawPath($borderPen, $frontPath)
        }
        finally {
            $borderPen.Dispose()
            $frontBrush.Dispose()
            $frontPath.Dispose()
        }

        # Subtle top highlight on front flap
        if ($Size -ge 24) {
            [float]$hlY = $frontY + [Math]::Max([float]1.0, $s * 0.025)
            $hlPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(140, 255, 245, 205), [Math]::Max([float]1.0, $s * 0.025))
            try {
                $g.DrawLine($hlPen, $pad + $rFront, $hlY, $pad + $w - $rFront, $hlY)
            }
            finally {
                $hlPen.Dispose()
            }
        }
    }
    finally {
        $g.Dispose()
    }
    return $bmp
}

function ConvertTo-DibFrame {
    param([System.Drawing.Bitmap]$Bmp)
    $w = $Bmp.Width
    $h = $Bmp.Height
    $rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
    $bmpData = $Bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $stride = $bmpData.Stride
        $raw = New-Object byte[] ($stride * $h)
        [System.Runtime.InteropServices.Marshal]::Copy($bmpData.Scan0, $raw, 0, $raw.Length)
    }
    finally {
        $Bmp.UnlockBits($bmpData)
    }

    $andStride = [int]([Math]::Floor(($w + 31) / 32) * 4)
    $andSize = $andStride * $h
    $xorSize = $w * $h * 4

    $ms = New-Object System.IO.MemoryStream
    $bw = New-Object System.IO.BinaryWriter($ms)
    try {
        $bw.Write([int]40)
        $bw.Write([int]$w)
        $bw.Write([int]($h * 2))
        $bw.Write([int16]1)
        $bw.Write([int16]32)
        $bw.Write([int]0)
        $bw.Write([int]($xorSize + $andSize))
        $bw.Write([int]0)
        $bw.Write([int]0)
        $bw.Write([int]0)
        $bw.Write([int]0)

        $andBytes = New-Object byte[] $andSize
        for ($y = $h - 1; $y -ge 0; $y--) {
            $srcRow = $y * $stride
            $bw.Write($raw, $srcRow, $w * 4)

            $andRow = ($h - 1 - $y) * $andStride
            for ($x = 0; $x -lt $w; $x++) {
                $alpha = $raw[$srcRow + $x * 4 + 3]
                if ($alpha -lt 128) {
                    $byteIdx = $andRow + [int][Math]::Floor($x / 8)
                    $bit = 7 - ($x % 8)
                    $andBytes[$byteIdx] = $andBytes[$byteIdx] -bor (1 -shl $bit)
                }
            }
        }

        $bw.Write($andBytes)
        $bw.Flush()
        return ,$ms.ToArray()
    }
    finally {
        $bw.Dispose()
        $ms.Dispose()
    }
}

$sizes = @(16, 32, 48, 256)
$frames = @()
foreach ($sz in $sizes) {
    $bmp = New-FolderIconBitmap -Size $sz
    try {
        if ($sz -eq 256) {
            $pngMs = New-Object System.IO.MemoryStream
            try {
                $bmp.Save($pngMs, [System.Drawing.Imaging.ImageFormat]::Png)
                $data = $pngMs.ToArray()
            }
            finally {
                $pngMs.Dispose()
            }
        }
        else {
            $data = ConvertTo-DibFrame -Bmp $bmp
        }
        $frames += [PSCustomObject]@{
            Size = $sz
            Data = $data
        }
    }
    finally {
        $bmp.Dispose()
    }
}

$fs = [System.IO.File]::Create($outIco)
$writer = New-Object System.IO.BinaryWriter($fs)
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$frames.Count)

    $offset = 6 + (16 * $frames.Count)
    foreach ($frame in $frames) {
        [byte]$dim = if ($frame.Size -ge 256) { 0 } else { [byte]$frame.Size }
        $writer.Write($dim)
        $writer.Write($dim)
        $writer.Write([byte]0)
        $writer.Write([byte]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frame.Data.Length)
        $writer.Write([uint32]$offset)
        $offset += $frame.Data.Length
    }

    foreach ($frame in $frames) {
        $writer.Write([byte[]]$frame.Data)
    }
    $writer.Flush()
}
finally {
    $writer.Dispose()
    $fs.Dispose()
}

$icoInfo = Get-Item $outIco
Write-Host ("Generated icon: {0} ({1:N2} KB)" -f $icoInfo.FullName, ($icoInfo.Length / 1024.0))
