# Builds Sudoku.exe using the C# compiler that ships with Windows (.NET Framework 4.x).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

# ---- generate icon.ico (PNG-compressed entries) ----
Add-Type -AssemblyName System.Drawing
$images = New-Object System.Collections.Generic.List[byte[]]
$sizes = @(16, 32, 48, 256)
foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $w = $s - 1; $d = $s * 0.36
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(0, 0, $d, $d, 180, 90)
    $path.AddArc($w - $d, 0, $d, $d, 270, 90)
    $path.AddArc($w - $d, $w - $d, $d, $d, 0, 90)
    $path.AddArc(0, $w - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $blue = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(50, 90, 175))
    $g.FillPath($blue, $path)
    $m = $s * 0.2; $len = $s - 2 * $m; $c = $len / 3
    $white = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)
    $g.FillRectangle($white, [single]($m + $c), [single]($m + $c), [single]$c, [single]$c)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), ([single][Math]::Max(1, $s / 22))
    for ($k = 1; $k -le 2; $k++) {
        $p = $m + $c * $k
        $g.DrawLine($pen, [single]$p, [single]$m, [single]$p, [single]($s - $m))
        $g.DrawLine($pen, [single]$m, [single]$p, [single]($s - $m), [single]$p)
    }
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $images.Add($ms.ToArray())
    $g.Dispose(); $bmp.Dispose()
}
$fs = [System.IO.File]::Create((Join-Path $root 'icon.ico'))
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$images[$i].Length); $bw.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Close()

# ---- compile ----
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe' }
& $csc /nologo /target:winexe /optimize+ /codepage:65001 /win32icon:icon.ico /out:Sudoku.exe `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll src\Sudoku.cs
if ($LASTEXITCODE -ne 0) { throw "Build failed" }
Write-Host "Built: $(Join-Path $root 'Sudoku.exe')"
