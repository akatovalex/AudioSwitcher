Add-Type -AssemblyName System.Drawing

$sizes = @(16, 24, 32, 48, 64, 256)
$pngBlobs = @()

foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $k = $s / 256.0

    # Закрашенный чёрный круг
    $black = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::Black)
    $g.FillEllipse($black, [float](8 * $k), [float](8 * $k), [float](240 * $k), [float](240 * $k))

    # Белый мегафон
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $pen20 = New-Object System.Drawing.Pen([System.Drawing.Color]::White, [float](20 * $k))
    $pen20.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen20.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

    $pen18 = New-Object System.Drawing.Pen([System.Drawing.Color]::White, [float](18 * $k))
    $pen18.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen18.EndCap = [System.Drawing.Drawing2D.LineCap]::Round

    # Тыльная часть
    $g.DrawLine($pen20, [float](60 * $k), [float](114 * $k), [float](60 * $k), [float](138 * $k))

    # Рупор
    $cone = @(
        (New-Object System.Drawing.PointF([float](64 * $k), [float](104 * $k))),
        (New-Object System.Drawing.PointF([float](182 * $k), [float](62 * $k))),
        (New-Object System.Drawing.PointF([float](182 * $k), [float](190 * $k))),
        (New-Object System.Drawing.PointF([float](64 * $k), [float](148 * $k)))
    )
    $g.FillPolygon($white, $cone)

    # Раструб
    $g.DrawLine($pen18, [float](184 * $k), [float](66 * $k), [float](184 * $k), [float](186 * $k))

    # Рукоятка
    $g.DrawLine($pen18, [float](84 * $k), [float](144 * $k), [float](96 * $k), [float](188 * $k))

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngBlobs += ,($ms.ToArray())

    $ms.Dispose(); $pen18.Dispose(); $pen20.Dispose(); $white.Dispose(); $black.Dispose(); $g.Dispose(); $bmp.Dispose()
}

# Запись многоразмерного .ico (PNG-in-ICO)
$fs = [System.IO.File]::Create((Join-Path $PSScriptRoot "app.ico"))
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $data = $pngBlobs[$i]
    $bw.Write([byte]$(if ($sz -eq 256) { 0 } else { $sz }))
    $bw.Write([byte]$(if ($sz -eq 256) { 0 } else { $sz }))
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length)
    $bw.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($data in $pngBlobs) { $bw.Write($data) }

$bw.Dispose(); $fs.Dispose()
Write-Host "app.ico created"