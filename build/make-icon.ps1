# アプリのアイコン (盾 + 経路の線) を描いて、PNG 7 サイズを束ねた .ico を作る。
# クラウド事業者のアイコンは製品自身のアイコンに使えない規約のため、自前で描く。
param([string]$Out = (Join-Path $PSScriptRoot '..\src\CloudSecNavi.App\app.ico'))

Add-Type -AssemblyName System.Drawing
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $k = $s / 256.0
    # 盾
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $pts = @(
        (New-Object System.Drawing.PointF (128 * $k), (14 * $k)),
        (New-Object System.Drawing.PointF (230 * $k), (52 * $k)),
        (New-Object System.Drawing.PointF (222 * $k), (150 * $k)),
        (New-Object System.Drawing.PointF (128 * $k), (244 * $k)),
        (New-Object System.Drawing.PointF (34 * $k), (150 * $k)),
        (New-Object System.Drawing.PointF (26 * $k), (52 * $k))
    )
    $path.AddPolygon($pts)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, $s), ([System.Drawing.Color]::FromArgb(255, 30, 90, 168)), ([System.Drawing.Color]::FromArgb(255, 15, 50, 110))
    $g.FillPath($brush, $path)
    # 経路 (3 つの点を結ぶ線)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(255, 255, 255, 255)), ([Math]::Max(1.5, 14 * $k))
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawLine($pen, (70 * $k), (160 * $k), (128 * $k), (100 * $k))
    $g.DrawLine($pen, (128 * $k), (100 * $k), (186 * $k), (160 * $k))
    $dot = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 196, 61))
    foreach ($c in @(@(70, 160), @(128, 100), @(186, 160))) {
        $r = [Math]::Max(2, 24 * $k)
        $g.FillEllipse($dot, ($c[0] * $k - $r), ($c[1] * $k - $r), (2 * $r), (2 * $r))
    }
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $pngs += , $ms.ToArray()
    $bmp.Dispose()
}
$fs = [System.IO.File]::Create($Out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $b = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Close()
Write-Output "icon: $Out"
