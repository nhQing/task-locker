# Sinh icon TaskLocker (ổ khóa trắng trên nền xanh bo góc) ở nhiều kích thước, đóng gói thành .ico
# (mỗi kích thước là một ảnh PNG nhúng — định dạng ICO hỗ trợ từ Windows Vista).
# Chạy bằng Windows PowerShell 5.1:  powershell -File tools\make-icon.ps1
param([string]$Output = "$PSScriptRoot\..\src\TaskLocker.App\Assets\TaskLocker.ico")

Add-Type -AssemblyName System.Drawing

function New-LockPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = [double]$size
    # Nền bo góc với gradient chéo
    $radius = [Math]::Max(2, $s * 0.22)
    $rect = New-Object System.Drawing.RectangleF ([float]($s*0.02)), ([float]($s*0.02)), ([float]($s*0.96)), ([float]($s*0.96))
    $bg = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = [float]($radius * 2)
    $bg.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $bg.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $bg.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $bg.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $bg.CloseFigure()
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 76, 194, 255)), ([System.Drawing.Color]::FromArgb(255, 0, 95, 184)), 45.0
    $g.FillPath($brush, $bg)

    # Càng khóa (shackle)
    $white = [System.Drawing.Color]::White
    $penWidth = [float][Math]::Max(1.5, $s * 0.085)
    $pen = New-Object System.Drawing.Pen $white, $penWidth
    $shackleW = [float]($s * 0.36)
    $shackleX = [float](($s - $shackleW) / 2)
    $shackleY = [float]($s * 0.20)
    $g.DrawArc($pen, $shackleX, $shackleY, $shackleW, $shackleW, 180, 180)
    $legTop = [float]($shackleY + $shackleW / 2)
    $legBottom = [float]($s * 0.50)
    $g.DrawLine($pen, $shackleX, $legTop, $shackleX, $legBottom)
    $g.DrawLine($pen, [float]($shackleX + $shackleW), $legTop, [float]($shackleX + $shackleW), $legBottom)

    # Thân khóa
    $bodyW = [float]($s * 0.54); $bodyH = [float]($s * 0.36)
    $bodyX = [float](($s - $bodyW) / 2); $bodyY = [float]($s * 0.45)
    $br = [float][Math]::Max(1, $s * 0.07) * 2
    $body = New-Object System.Drawing.Drawing2D.GraphicsPath
    $body.AddArc($bodyX, $bodyY, $br, $br, 180, 90)
    $body.AddArc($bodyX + $bodyW - $br, $bodyY, $br, $br, 270, 90)
    $body.AddArc($bodyX + $bodyW - $br, $bodyY + $bodyH - $br, $br, $br, 0, 90)
    $body.AddArc($bodyX, $bodyY + $bodyH - $br, $br, $br, 90, 90)
    $body.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush $white), $body)

    # Lỗ khóa (bỏ ở kích thước quá nhỏ cho đỡ nhoè)
    if ($size -ge 24) {
        $hole = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 0, 95, 184))
        $hr = [float]($s * 0.075)
        $cx = [float]($s / 2); $cy = [float]($bodyY + $bodyH * 0.42)
        $g.FillEllipse($hole, [float]($cx - $hr), [float]($cy - $hr), [float]($hr * 2), [float]($hr * 2))
        $g.FillRectangle($hole, [float]($cx - $hr * 0.45), $cy, [float]($hr * 0.9), [float]($bodyH * 0.32))
    }

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = @($sizes | ForEach-Object { ,(New-LockPng $_) })

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$images[$i].Length); $w.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Flush()

New-Item -ItemType Directory -Force (Split-Path $Output) | Out-Null
[System.IO.File]::WriteAllBytes((Resolve-Path -LiteralPath (Split-Path $Output)).Path + '\' + (Split-Path $Output -Leaf), $out.ToArray())
# Thêm bản PNG 256px để xem trước / dùng trong README
[System.IO.File]::WriteAllBytes((Resolve-Path -LiteralPath (Split-Path $Output)).Path + '\TaskLocker-256.png', $images[-1])
"Đã tạo $Output"
