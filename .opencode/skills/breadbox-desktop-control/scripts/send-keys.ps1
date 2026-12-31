# Send keyboard input to the main BreadBox window (or the current foreground window
# when no session/process is given).
# -Keys accepts space-separated tokens/chords: CTRL+S, ALT+F4, ENTER, TAB, ESC, F5, UP, A, 1
# -Text types literal text (including newlines as ENTER) using Unicode input.
[CmdletBinding()]
param(
    [string]$SessionDir,
    [int]$ProcessId = 0,
    [string]$Keys,
    [string]$Text,
    [int]$TokenDelayMilliseconds = 80,
    [switch]$NoActivate
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\breadbox-common.ps1"
Initialize-BreadDpiAwareness

if (-not $Keys -and -not $Text) { throw 'Pass -Keys and/or -Text.' }

$targetWindow = $null
if ($SessionDir -or $ProcessId -gt 0) {
    $ctx = Resolve-BreadContext -SessionDir $SessionDir -ProcessId $ProcessId
    $ProcessId = $ctx.ProcessId
    $targetWindow = Get-BreadWindowInfo -ProcessId $ProcessId
    if ($null -eq $targetWindow) { throw "No visible Bread window found for process $ProcessId." }
    if ($targetWindow.Minimized) { throw 'Bread window is minimized. Restore it first with set-window.ps1 -State Normal.' }
    if (-not $NoActivate) {
        $activated = [BreadNative]::ForceForeground([IntPtr]$targetWindow.Handle)
        Start-Sleep -Milliseconds 180
        if (-not $activated) { Write-Output 'WARNING=Could not confirm the Bread window became foreground; keys go to the current foreground window.' }
    }
}
$foreground = [BreadNative]::GetForegroundWindow()
$foregroundTitle = if ($foreground -ne [IntPtr]::Zero) { [BreadNative]::GetWindowTitle($foreground) } else { '' }
if ($targetWindow -and -not $NoActivate -and $foreground -ne [IntPtr]$targetWindow.Handle) {
    Write-Output "WARNING=Foreground window is '$foregroundTitle', not the Bread window. Stop if this is not intended."
}

if ($Keys) {
    Send-BreadKeySequence -Keys $Keys -DelayMilliseconds $TokenDelayMilliseconds
    Write-Output "KEYS_SENT=$Keys"
}
if ($Text) {
    Send-BreadLiteralText -Text $Text
    Write-Output ("TEXT_SENT_LENGTH={0}" -f $Text.Length)
}
Start-Sleep -Milliseconds 150

Write-Output ("FOREGROUND_WINDOW_TITLE=" + [BreadNative]::GetWindowTitle([BreadNative]::GetForegroundWindow()))
if ($targetWindow) {
    Write-Output "TARGET_PROCESS_ID=$ProcessId"
    Write-Output "TARGET_WINDOW_HANDLE=$($targetWindow.HandleHex)"
    Write-Output "TARGET_WINDOW_TITLE=$($targetWindow.Title)"
}
exit 0
