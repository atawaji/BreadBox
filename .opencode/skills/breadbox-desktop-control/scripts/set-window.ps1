# Restore, minimize, maximize, move or resize the main BreadBox window.
# Width/Height/X/Y are physical pixels (outer window bounds). Resizing does NOT change
# the Windows display scale; changing display scale is a system setting that requires
# explicit user permission.
[CmdletBinding()]
param(
    [string]$SessionDir,
    [int]$ProcessId = 0,
    [ValidateSet('Normal', 'Restore', 'Maximized', 'Minimized')]
    [string]$State,
    [int]$X = [int]::MinValue,
    [int]$Y = [int]::MinValue,
    [int]$Width = 0,
    [int]$Height = 0,
    [switch]$BringToFront
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\breadbox-common.ps1"
Initialize-BreadDpiAwareness

$hasMove = ($X -ne [int]::MinValue) -or ($Y -ne [int]::MinValue) -or ($Width -gt 0) -or ($Height -gt 0)
if (-not $State -and -not $hasMove -and -not $BringToFront) {
    throw 'Specify -State, one or more of -X/-Y/-Width/-Height, or -BringToFront.'
}
if ($Width -lt 0 -or $Height -lt 0) { throw '-Width and -Height must not be negative.' }
if ($Width -gt 0 -and $Width -lt 200) { throw '-Width looks too small (minimum 200 pixels).' }
if ($Height -gt 0 -and $Height -lt 200) { throw '-Height looks too small (minimum 200 pixels).' }

$ctx = Resolve-BreadContext -SessionDir $SessionDir -ProcessId $ProcessId
$ProcessId = $ctx.ProcessId
$window = Get-BreadWindowInfo -ProcessId $ProcessId
if ($null -eq $window) {
    $hidden = Get-BreadWindowInfo -ProcessId $ProcessId -IncludeHidden
    if ($null -eq $hidden) {
        throw "No Bread window found for process $ProcessId."
    }
    if ($State -in @('Normal', 'Restore') -or $hasMove -or $BringToFront) {
        if (-not (Show-BreadHiddenWindow -ProcessId $ProcessId)) {
            throw "Bread window is hidden to the system tray and could not be restored via the app activation event. Restore it from the tray icon first."
        }
        $window = Get-BreadWindowInfo -ProcessId $ProcessId
        if ($null -eq $window) { throw "Bread window is still hidden after restore attempt." }
    }
    else {
        throw "Bread window is hidden to the system tray (for example after -State Minimized with MinimizeToTray=true). Pass -State Normal to restore it via the app activation event."
    }
}
elseif (-not $window.Visible) {
    if ($State -in @('Normal', 'Restore') -or $hasMove -or $BringToFront) {
        if (-not (Show-BreadHiddenWindow -ProcessId $ProcessId)) {
            throw "Bread window is hidden to the system tray and could not be restored via the app activation event. Restore it from the tray icon first."
        }
        $window = Get-BreadWindowInfo -ProcessId $ProcessId
        if ($null -eq $window) { throw "Bread window is still hidden after restore attempt." }
    }
}
$before = $window
$hwnd = [IntPtr]$window.Handle

if ($State) {
    $cmd = switch ($State) {
        'Normal' { 9 }     # SW_RESTORE
        'Restore' { 9 }    # SW_RESTORE
        'Maximized' { 3 }  # SW_MAXIMIZE
        'Minimized' { 6 }  # SW_MINIMIZE
    }
    [void][BreadNative]::ShowWindow($hwnd, $cmd)
    Start-Sleep -Milliseconds 350
}

if ($hasMove) {
    if ([BreadNative]::IsIconic($hwnd) -or [BreadNative]::IsZoomed($hwnd)) {
        [void][BreadNative]::ShowWindow($hwnd, 9)
        Start-Sleep -Milliseconds 250
    }
    $current = Get-BreadWindowInfo -ProcessId $ProcessId
    if ($null -eq $current) { throw 'Bread window disappeared before moving/resizing.' }
    $targetX = if ($X -ne [int]::MinValue) { $X } else { $current.X }
    $targetY = if ($Y -ne [int]::MinValue) { $Y } else { $current.Y }
    $targetW = if ($Width -gt 0) { $Width } else { $current.Width }
    $targetH = if ($Height -gt 0) { $Height } else { $current.Height }
    $moved = [BreadNative]::MoveWindow($hwnd, $targetX, $targetY, $targetW, $targetH, $true)
    if (-not $moved) { throw "MoveWindow failed for window $($window.HandleHex) with target ${targetX},${targetY},${targetW}x${targetH}." }
    Start-Sleep -Milliseconds 350
}

if ($BringToFront) {
    [void][BreadNative]::ForceForeground($hwnd)
    Start-Sleep -Milliseconds 200
}

$after = Get-BreadWindowInfo -ProcessId $ProcessId
if ($null -eq $after) {
    $hiddenAfter = Get-BreadWindowInfo -ProcessId $ProcessId -IncludeHidden
    if ($null -ne $hiddenAfter -and -not $hiddenAfter.Visible) {
        Write-Output "WARNING=The Bread window is now hidden to the system tray (MinimizeToTray=true). Restore it with: set-window.ps1 -SessionDir '<SESSION_DIR>' -State Normal (uses the app activation event)."
        $after = $hiddenAfter
    }
    else {
        throw 'Bread window disappeared after the window change.'
    }
}

Write-Output "PROCESS_ID=$ProcessId"
Write-Output "WINDOW_HANDLE=$($after.HandleHex)"
Write-Output "WINDOW_TITLE=$($after.Title)"
Write-Output "BEFORE_RECT=$($before.X),$($before.Y),$($before.Width),$($before.Height)"
Write-Output "BEFORE_CLIENT_SIZE=$($before.ClientWidth)x$($before.ClientHeight)"
Write-Output "AFTER_RECT=$($after.X),$($after.Y),$($after.Width),$($after.Height)"
Write-Output "AFTER_CLIENT_SIZE=$($after.ClientWidth)x$($after.ClientHeight)"
Write-Output "WINDOW_DPI=$($after.Dpi)"
Write-Output "WINDOW_SCALE_PERCENT=$($after.ScalePercent)"
Write-Output "WINDOW_VISIBLE=$($after.Visible)"
Write-Output "WINDOW_MINIMIZED=$($after.Minimized)"
Write-Output "WINDOW_MAXIMIZED=$([BreadNative]::IsZoomed([IntPtr]$after.Handle))"
Write-Output "FOREGROUND=$([BreadNative]::GetForegroundWindow() -eq [IntPtr]$after.Handle)"
exit 0
