# Draws movie-columns.ico: a detail list whose middle column holds a star. Only needed to change the icon.
Add-Type -AssemblyName System.Drawing
$pngs = foreach ($n in 16, 24, 32, 48, 256) {
    $b = New-Object Drawing.Bitmap $n, $n; $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $u = $n / 16
    $bg = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(31, 41, 55)); $p = New-Object Drawing.Drawing2D.GraphicsPath; $r = 5 * $u
    $p.AddArc(0, 0, $r, $r, 180, 90); $p.AddArc($n - $r - 1, 0, $r, $r, 270, 90); $p.AddArc($n - $r - 1, $n - $r - 1, $r, $r, 0, 90); $p.AddArc(0, $n - $r - 1, $r, $r, 90, 90); $p.CloseFigure(); $g.FillPath($bg, $p)
    $line = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(148, 163, 184))
    foreach ($y in 3.5, 7.25, 11) { $g.FillRectangle($line, [single](2 * $u), [single]($y * $u), [single](3 * $u), [single](1.5 * $u)) }
    $star = for ($i = 0; $i -lt 10; $i++) { $a = [Math]::PI * ($i / 5 - 0.5); $q = if ($i % 2) { 2.1 } else { 5 }; New-Object Drawing.PointF ([single]((10 + $q * [Math]::Cos($a)) * $u)), ([single]((8.4 + $q * [Math]::Sin($a)) * $u)) }
    $g.FillPolygon((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(250, 204, 21))), [Drawing.PointF[]]$star)
    $m = New-Object IO.MemoryStream; $b.Save($m, 'Png'); , @($n, $m.ToArray())
}
$o = New-Object IO.MemoryStream; $w = New-Object IO.BinaryWriter $o
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$pngs.Count); $at = 6 + 16 * $pngs.Count
foreach ($i in $pngs) { $s = [byte]($i[0] % 256); $w.Write($s); $w.Write($s); $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$i[1].Length); $w.Write([uint32]$at); $at += $i[1].Length }
foreach ($i in $pngs) { $w.Write([byte[]]$i[1]) }
[IO.File]::WriteAllBytes("$PSScriptRoot\movie-columns.ico", $o.ToArray())
