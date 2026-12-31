# Capture a screenshot of the BreadBox window (or the desktop) to a PNG file.
# Modes:
#   window     PrintWindow of the whole window (works when occluded)
#   client     PrintWindow of the client area only (no frame/title bar)
#   screen     CopyFromScreen of the window rectangle (use -BringToFront for occluded windows)
#   region     CopyFromScreen of -X/-Y/-Width/-Height (physical pixels)
#   fullscreen CopyFromScreen of the entire virtual desktop
[CmdletBinding()]
param(
    [string]$SessionDir,
    [int]$ProcessId = 0,
    [ValidateSet('window', 'client', 'screen', 'region', 'fullscreen')]
    [string]$Mode = 'window',
    [string]$OutFile,
    [int]$X = 0,
    [int]$Y = 0,
    [int]$Width = 0,
    [int]$Height = 0,
    [switch]$BringToFront,
    [switch]$FallbackToScreen
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\breadbox-common.ps1"
Initialize-BreadDpiAwareness

Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms

function Get-BlankStats {
    param([System.Drawing.Bitmap]$Bitmap)
    $stepX = [Math]::Max(1, [int]($Bitmap.Width / 20))
    $stepY = [Math]::Max(1, [int]($Bitmap.Height / 20))
    $colors = New-Object 'System.Collections.Generic.HashSet[int]'
    $minLum = 255.0
    $maxLum = 0.0
    for ($py = 0; $py -lt $Bitmap.Height; $py += $stepY) {
        for ($px = 0; $px -lt $Bitmap.Width; $px += $stepX) {
            $c = $Bitmap.GetPixel($px, $py)
            [void]$colors.Add($c.ToArgb())
            $lum = 0.2126 * $c.R + 0.7152 * $c.G + 0.0722 * $c.B
            if ($lum -lt $minLum) { $minLum = $lum }
            if ($lum -gt $maxLum) { $maxLum = $lum }
        }
    }
    return [pscustomobject]@{
        SampledColors = $colors.Count
        MinLuminance = [math]::Round($minLum, 1)
        MaxLuminance = [math]::Round($maxLum, 1)
        LikelyBlank = ($colors.Count -le 1)
    }
}

function New-ScreenRegionBitmap {
    param([int]$RegionX, [int]$RegionY, [int]$RegionWidth, [int]$RegionHeight)
    if ($RegionWidth -le 0 -or $RegionHeight -le 0) { throw 'Capture region has non-positive size.' }
    $bmp = [System.Drawing.Bitmap]::new($RegionWidth, $RegionHeight, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.CopyFromScreen($RegionX, $RegionY, 0, 0, [System.Drawing.Size]::new($RegionWidth, $RegionHeight))
    }
    finally {
        $g.Dispose()
    }
    return $bmp
}

function Get-WindowRectValue {
    param($Window)
    return [pscustomobject]@{ X = [int]$Window.X; Y = [int]$Window.Y; Width = [int]$Window.Width; Height = [int]$Window.Height }
}

$window = $null
$ctx = $null
if ($Mode -in @('window', 'client', 'screen')) {
    $ctx = Resolve-BreadContext -SessionDir $SessionDir -ProcessId $ProcessId
    $ProcessId = $ctx.ProcessId
    $window = Get-BreadWindowInfo -ProcessId $ProcessId
    if ($null -eq $window) {
        $hidden = Get-BreadWindowInfo -ProcessId $ProcessId -IncludeHidden
        if ($null -ne $hidden) {
            throw "Bread window exists but is hidden (likely minimized to tray). Use set-window.ps1 -State Normal (or restore from the tray) before capturing."
        }
        throw "No window found for Bread process $ProcessId."
    }
    if ($Mode -ne 'screen' -and ($window.Minimized -or -not $window.Visible -or $window.Width -le 0 -or $window.Height -le 0)) {
        throw "Bread window is minimized/hidden or has no size (visible=$($window.Visible), minimized=$($window.Minimized), size=$($window.Width)x$($window.Height)). Restore it with set-window.ps1 -State Normal first."
    }
    if ($BringToFront -or ($Mode -eq 'screen' -and $window.Minimized)) {
        [void][BreadNative]::ForceForeground([IntPtr]$window.Handle) # restores only if minimized
        Start-Sleep -Milliseconds 350
        $window = Get-BreadWindowInfo -ProcessId $ProcessId
        if ($null -eq $window) { throw "Bread window disappeared after restoring/activating it." }
    }
}
elseif ($Mode -eq 'region') {
    if ($Width -le 0 -or $Height -le 0) { throw '-Mode region requires -Width and -Height greater than 0 (and optionally -X/-Y in physical pixels).' }
}
elseif ($Mode -eq 'fullscreen') {
    $ProcessId = 0
}

$sourceSessionDir = $null
if ($SessionDir) { $sourceSessionDir = [IO.Path]::GetFullPath($SessionDir) }
elseif ($ctx -and $ctx.SessionDir) { $sourceSessionDir = $ctx.SessionDir }
elseif ($env:BREAD_QA_SESSION) { $sourceSessionDir = [IO.Path]::GetFullPath($env:BREAD_QA_SESSION) }

if (-not $OutFile) {
    $dir = if ($sourceSessionDir) { Join-Path $sourceSessionDir 'captures' } else { 'C:\Temp\opencode\bread-qa\captures' }
    [void](New-Item -ItemType Directory -Path $dir -Force)
    $OutFile = Join-Path $dir ("bread-{0}-{1}.png" -f (Get-Date -Format 'yyyyMMdd-HHmmss-fff'), $Mode)
}
else {
    $OutFile = [IO.Path]::GetFullPath($OutFile)
    $parent = Split-Path -Parent $OutFile
    if ($parent -and -not (Test-Path -LiteralPath $parent)) { [void](New-Item -ItemType Directory -Path $parent -Force) }
}

$bmp = $null
$captureSource = $null
$fallbackReason = $null
try {
    if ($Mode -eq 'window' -or $Mode -eq 'client') {
        $w = if ($Mode -eq 'client') { [int]$window.ClientWidth } else { [int]$window.Width }
        $h = if ($Mode -eq 'client') { [int]$window.ClientHeight } else { [int]$window.Height }
        if ($w -le 0 -or $h -le 0) { throw "Window has invalid capture size: ${w}x${h}." }
        $bmp = [System.Drawing.Bitmap]::new($w, $h, [System.Drawing.Imaging.PixelFormat]::Format24bppRgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        $hdc = $g.GetHdc()
        $flags = if ($Mode -eq 'client') { 3 } else { 2 } # PW_CLIENTONLY(1) | PW_RENDERFULLCONTENT(2)
        $ok = $false
        try {
            $ok = [BreadNative]::PrintWindow([IntPtr]$window.Handle, $hdc, [uint32]$flags)
        }
        finally {
            $g.ReleaseHdc($hdc)
            $g.Dispose()
        }
        if (-not $ok) {
            $bmp.Dispose()
            $bmp = $null
            if (-not $FallbackToScreen) { throw "PrintWindow failed for window $($window.HandleHex). Retry with -Mode screen -BringToFront." }
            $fallbackReason = 'PrintWindow returned false'
        }
        else {
            $captureSource = 'PrintWindow'
            $stats = Get-BlankStats -Bitmap $bmp
            if ($stats.LikelyBlank -and $FallbackToScreen) {
                $bmp.Dispose()
                $bmp = $null
                $fallbackReason = 'PrintWindow produced a uniform (likely blank) image'
            }
        }
        if ($null -eq $bmp -and $FallbackToScreen) {
            [void][BreadNative]::ForceForeground([IntPtr]$window.Handle)
            Start-Sleep -Milliseconds 300
            if ($Mode -eq 'client') {
                $window = Get-BreadWindowInfo -ProcessId $ProcessId
                $bmp = New-ScreenRegionBitmap -RegionX $window.ClientX -RegionY $window.ClientY -RegionWidth $window.ClientWidth -RegionHeight $window.ClientHeight
            }
            else {
                $bmp = New-ScreenRegionBitmap -RegionX $window.X -RegionY $window.Y -RegionWidth $window.Width -RegionHeight $window.Height
            }
            $captureSource = 'CopyFromScreen(fallback)'
        }
    }
    elseif ($Mode -eq 'screen') {
        $rect = Get-WindowRectValue -Window $window
        if ($rect.Width -le 0 -or $rect.Height -le 0) { throw "Window rectangle is empty: $($rect.X),$($rect.Y),$($rect.Width),$($rect.Height)." }
        $fg = [BreadNative]::GetForegroundWindow()
        if ($fg -ne [IntPtr]$window.Handle) {
            Write-Output 'WARNING=The Bread window is not the foreground window; screen capture may include occluding windows. Use -BringToFront to raise it first.'
        }
        $bmp = New-ScreenRegionBitmap -RegionX $rect.X -RegionY $rect.Y -RegionWidth $rect.Width -RegionHeight $rect.Height
        $captureSource = 'CopyFromScreen'
    }
    elseif ($Mode -eq 'region') {
        $bmp = New-ScreenRegionBitmap -RegionX $X -RegionY $Y -RegionWidth $Width -RegionHeight $Height
        $captureSource = 'CopyFromScreen'
    }
    elseif ($Mode -eq 'fullscreen') {
        $vx = [BreadNative]::GetSystemMetrics(76)
        $vy = [BreadNative]::GetSystemMetrics(77)
        $vw = [BreadNative]::GetSystemMetrics(78)
        $vh = [BreadNative]::GetSystemMetrics(79)
        $bmp = New-ScreenRegionBitmap -RegionX $vx -RegionY $vy -RegionWidth $vw -RegionHeight $vh
        $captureSource = 'CopyFromScreen'
    }

    if ($null -eq $bmp) { throw 'Screenshot capture produced no bitmap.' }
    $blank = Get-BlankStats -Bitmap $bmp
    $bmp.Save($OutFile, [System.Drawing.Imaging.ImageFormat]::Png)
    $captureWidth = $bmp.Width
    $captureHeight = $bmp.Height

    Write-Output "SCREENSHOT_PATH=$OutFile"
    Write-Output "MODE=$Mode"
    Write-Output "CAPTURE_SOURCE=$captureSource"
    Write-Output "WIDTH=$captureWidth"
    Write-Output "HEIGHT=$captureHeight"
    if ($fallbackReason) { Write-Output "FALLBACK_REASON=$fallbackReason" }
    Write-Output "SAMPLED_COLORS=$($blank.SampledColors)"
    Write-Output "LUMINANCE_RANGE=$($blank.MinLuminance)-$($blank.MaxLuminance)"
    Write-Output "BLANK_WARNING=$($blank.LikelyBlank)"
    if ($blank.LikelyBlank) {
        Write-Output 'WARNING=Captured image looks uniform/blank. Try -Mode screen -BringToFront or restore the window and verify the app is rendering.'
    }
    if ($null -ne $window) {
        Write-Output "PROCESS_ID=$ProcessId"
        Write-Output "WINDOW_HANDLE=$($window.HandleHex)"
        Write-Output "WINDOW_TITLE=$($window.Title)"
        Write-Output "WINDOW_RECT=$($window.X),$($window.Y),$($window.Width),$($window.Height)"
        Write-Output "WINDOW_CLIENT_RECT=$($window.ClientX),$($window.ClientY),$($window.ClientWidth),$($window.ClientHeight)"
        Write-Output "WINDOW_DPI=$($window.Dpi)"
        Write-Output "WINDOW_SCALE_PERCENT=$($window.ScalePercent)"
        Write-Output "WINDOW_MINIMIZED=$($window.Minimized)"
    }
    exit 0
}
finally {
    if ($null -ne $bmp) { $bmp.Dispose() }
}
