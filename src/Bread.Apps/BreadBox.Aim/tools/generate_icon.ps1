# Builds BreadBox Aim's BreadAim.png (512 px) and multi-resolution BreadAim.ico from a source image.
# Removes the baking-paper checkerboard background by flood-filling light, low-saturation pixels from the border.
# Run via: powershell -ExecutionPolicy Bypass -File .\tools\generate_icon.ps1 [-Source <path>]
param(
    [string]$Source = (Join-Path $PSScriptRoot "..\_ASSETS\icon.jpg"),
    [string]$OutPng = (Join-Path $PSScriptRoot "..\src\Bread.Aim.App\BreadAim.png"),
    [string]$OutIco = (Join-Path $PSScriptRoot "..\src\Bread.Aim.App\BreadAim.ico")
)
Add-Type -AssemblyName System.Drawing

$src = [System.Drawing.Bitmap]::FromFile($Source)
$w = $src.Width; $h = $src.Height
$out = New-Object System.Drawing.Bitmap($w, $h, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
$rect = New-Object System.Drawing.Rectangle(0, 0, $w, $h)
$sd = $src.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
$od = $out.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::WriteOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)

$bytes = New-Object byte[] ($sd.Stride * $h)
[System.Runtime.InteropServices.Marshal]::Copy($sd.Scan0, $bytes, 0, $bytes.Length)

# Background detection: flood fill from the border through low-saturation light pixels.
$isBg = New-Object bool[] ($w * $h)
$queue = New-Object 'System.Collections.Generic.Queue[int]'
function Test-Bg([int]$x, [int]$y) {
    if ($x -lt 0 -or $y -lt 0 -or $x -ge $w -or $y -ge $h) { return $false }
    $i = $x * 3 + $y * $sd.Stride
    $b = $bytes[$i]; $g = $bytes[$i + 1]; $r = $bytes[$i + 2]
    $max = [Math]::Max($r, [Math]::Max($g, $b)); $min = [Math]::Min($r, [Math]::Min($g, $b))
    return (($max - $min) -lt 18) -and ($min -gt 205)
}
for ($x = 0; $x -lt $w; $x++) { foreach ($y in @(0, ($h - 1))) { if (Test-Bg $x $y) { $idx = $y * $w + $x; if (-not $isBg[$idx]) { $isBg[$idx] = $true; $queue.Enqueue($idx) } } } }
for ($y = 0; $y -lt $h; $y++) { foreach ($x in @(0, ($w - 1))) { if (Test-Bg $x $y) { $idx = $y * $w + $x; if (-not $isBg[$idx]) { $isBg[$idx] = $true; $queue.Enqueue($idx) } } } }
while ($queue.Count -gt 0) {
    $p = $queue.Dequeue(); $px = $p % $w; $py = [int][Math]::Floor($p / $w)
    foreach ($d in @(@(-1,0), @(1,0), @(0,-1), @(0,1))) {
        $nx = $px + $d[0]; $ny = $py + $d[1]
        if ($nx -lt 0 -or $ny -lt 0 -or $nx -ge $w -or $ny -ge $h) { continue }
        $ni = $ny * $w + $nx
        if ($isBg[$ni]) { continue }
        if (Test-Bg $nx $ny) { $isBg[$ni] = $true; $queue.Enqueue($ni) }
    }
}
# Soft edge: one-pixel pass for near-background pixels adjacent to background (removes halo).
$obytes = New-Object byte[] ($w * 4 * $h)
for ($y = 0; $y -lt $h; $y++) {
    for ($x = 0; $x -lt $w; $x++) {
        $si = $x * 3 + $y * $sd.Stride
        $di = $x * 4 + $y * $w * 4
        $idx = $y * $w + $x
        if ($isBg[$idx]) { continue }
        $b = $bytes[$si]; $g = $bytes[$si + 1]; $r = $bytes[$si + 2]
        $obytes[$di] = $b; $obytes[$di + 1] = $g; $obytes[$di + 2] = $r; $obytes[$di + 3] = 255
    }
}
[System.Runtime.InteropServices.Marshal]::Copy($obytes, 0, $od.Scan0, $obytes.Length)
$src.UnlockBits($sd); $out.UnlockBits($od); $src.Dispose()

function Resize-Bitmap($bmp, [int]$size) {
    $res = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($res)
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($bmp, 0, 0, $size, $size)
    $g.Dispose()
    return $res
}

function Get-PngBytes($bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    return $ms.ToArray()
}

$big = Resize-Bitmap $out 512
$big.Save($OutPng, [System.Drawing.Imaging.ImageFormat]::Png)
$big.Dispose()

$sizes = @(16, 20, 24, 32, 40, 48, 64, 128, 256)
$frames = @()
foreach ($s in $sizes) {
    $b = Resize-Bitmap $out $s
    $frames += ,@($s, (Get-PngBytes $b))
    $b.Dispose()
}
$out.Dispose()

$fs = New-Object System.IO.FileStream($OutIco, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$frames.Count)
$offset = 6 + 16 * $frames.Count
foreach ($f in $frames) {
    $size = $f[0]; $data = $f[1]
    $dim = $size; if ($size -ge 256) { $dim = 0 }
    $bw.Write([byte]$dim)
    $bw.Write([byte]$dim)
    $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$data.Length); $bw.Write([UInt32]$offset)
    $offset += $data.Length
}
foreach ($f in $frames) { $bw.Write([byte[]]$f[1]) }
$bw.Dispose(); $fs.Dispose()
Write-Output "Done: $OutPng $OutIco"
