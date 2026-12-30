param([string]$Out = (Join-Path $PSScriptRoot '..\LumenVPN-Logo.png'))
Add-Type -AssemblyName System.Drawing
$S = 1260
$bmp = New-Object Drawing.Bitmap $S, $S, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
$g = [Drawing.Graphics]::FromImage($bmp)
$g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
$g.Clear([Drawing.Color]::Transparent)
function RoundRect($x, $y, $w, $h, $r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); return $p
}
$tile = RoundRect 105 105 1050 1050 250
# soft shadow under the tile
for ($i = 14; $i -ge 1; $i--) {
    $sh = RoundRect (105 - $i) (125 - $i + 6) (1050 + 2 * $i) (1050 + 2 * $i) (250 + $i)
    $b = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(3, 20, 40, 120)); $g.FillPath($b, $sh); $b.Dispose(); $sh.Dispose()
}
$rect = New-Object Drawing.Rectangle 105, 105, 1050, 1050
$grad = New-Object Drawing.Drawing2D.LinearGradientBrush $rect, ([Drawing.Color]::FromArgb(255, 94, 214, 255)), ([Drawing.Color]::FromArgb(255, 88, 70, 230)), 55
$blend = New-Object Drawing.Drawing2D.ColorBlend 3
$blend.Colors = @([Drawing.Color]::FromArgb(255, 100, 220, 255), [Drawing.Color]::FromArgb(255, 20, 132, 255), [Drawing.Color]::FromArgb(255, 94, 80, 235))
$blend.Positions = @(0.0, 0.5, 1.0)
$grad.InterpolationColors = $blend
$g.FillPath($grad, $tile)
# glass sheen
$g.SetClip($tile)
$sheen = RoundRect 105 105 1050 520 250
$sb = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Rectangle 105, 105, 1050, 520), ([Drawing.Color]::FromArgb(110, 255, 255, 255)), ([Drawing.Color]::FromArgb(0, 255, 255, 255)), 90
$g.FillPath($sb, $sheen)
$g.ResetClip()
# rim light
$pen = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(110, 255, 255, 255)), 5
$g.DrawPath($pen, (RoundRect 108 108 1044 1044 247))
# glyph: open ring + orb
$cx = 630; $cy = 630; $R = 285
$ring = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(245, 255, 255, 255)), 78
$ring.StartCap = 'Round'; $ring.EndCap = 'Round'
$g.DrawArc($ring, ($cx - $R), ($cy - $R), (2 * $R), (2 * $R), -52, 292)
$orbPath = New-Object Drawing.Drawing2D.GraphicsPath
$orbPath.AddEllipse(($cx - 118), ($cy - 118), 236, 236)
$pb = New-Object Drawing.Drawing2D.PathGradientBrush $orbPath
$pb.CenterColor = [Drawing.Color]::FromArgb(255, 255, 255, 255)
$pb.SurroundColors = @([Drawing.Color]::FromArgb(235, 214, 240, 255))
$pb.CenterPoint = New-Object Drawing.PointF ($cx - 30), ($cy - 38)
$g.FillPath($pb, $orbPath)
$g.Dispose()
$bmp.Save($Out, [Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Host "Saved $Out"
