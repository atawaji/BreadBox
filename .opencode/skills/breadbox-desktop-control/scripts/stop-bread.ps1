# Close a Bread.exe process started by start-bread.ps1 and optionally restore the
# %LocalAppData%\Bread profile that was backed up before launch.
# -RestoreProfile archives the post-session profile into the session directory first,
# then copies the pre-session backup back. It refuses to run while another Bread
# process is alive.
[CmdletBinding()]
param(
    [string]$SessionDir,
    [int]$ProcessId = 0,
    [switch]$RestoreProfile,
    [switch]$Force,
    [int]$TimeoutSeconds = 15,
    [switch]$PrintJson
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\breadbox-common.ps1"

$resolvedSessionDir = $null
$session = $null
$sessionPath = $null
if ($SessionDir) {
    $s = Get-BreadSession -SessionDir $SessionDir
    $resolvedSessionDir = $s.SessionDir
    $session = $s.Session
    $sessionPath = $s.SessionJsonPath
    if ($ProcessId -le 0 -and $null -ne $session.processId) { $ProcessId = [int]$session.processId }
}
elseif ($env:BREAD_QA_SESSION) {
    $s = Get-BreadSession -SessionDir $env:BREAD_QA_SESSION
    $resolvedSessionDir = $s.SessionDir
    $session = $s.Session
    $sessionPath = $s.SessionJsonPath
    if ($ProcessId -le 0 -and $null -ne $session.processId) { $ProcessId = [int]$session.processId }
}

if ($ProcessId -le 0 -and $null -eq $session) {
    throw 'Pass -SessionDir (from start-bread.ps1) or -ProcessId for a Bread.exe process.'
}

$proc = $null
if ($ProcessId -gt 0) {
    $proc = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
}
if ($null -ne $proc) {
    $isBread = $false
    try {
        if ($proc.ProcessName -eq 'Bread' -or $proc.ProcessName -eq 'Bread.Desktop') { $isBread = $true }
        elseif ($proc.Path -and ([IO.Path]::GetFileName($proc.Path) -ieq 'Bread.exe')) { $isBread = $true }
    }
    catch {
        if ($proc.ProcessName -eq 'Bread' -or $proc.ProcessName -eq 'Bread.Desktop') { $isBread = $true }
    }
    if (-not $isBread) {
        throw "Process $ProcessId ($($proc.ProcessName)) is not Bread.exe; refusing to stop it."
    }
}

$alreadyExited = $false
$graceful = $false
$forced = $false

if ($null -eq $proc) {
    $alreadyExited = $true
}
else {
    try { [void]$proc.CloseMainWindow() } catch { }
    foreach ($h in [BreadNative]::GetProcessTopLevelWindows([uint32]$ProcessId)) {
        if ([BreadNative]::IsWindow($h)) {
            # WM_CLOSE fallback for hidden-to-tray or non-main windows.
            [void][BreadNative]::PostMessage($h, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
        }
    }
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $exited = $false
    while ((Get-Date) -lt $deadline) {
        $proc.Refresh()
        if ($proc.HasExited) { $exited = $true; break }
        Start-Sleep -Milliseconds 200
    }
    if ($exited) {
        $graceful = $true
    }
    else {
        if (-not $Force) {
            $visibleWindow = Get-BreadWindowInfo -ProcessId $ProcessId
            $anyWindow = Get-BreadWindowInfo -ProcessId $ProcessId -IncludeHidden
            if ($null -eq $visibleWindow -and $null -ne $anyWindow) {
                throw ("Bread process {0} did not exit within {1} s: its window was hidden to the system tray instead of closing (CloseToTray=true), so the process is still running. Graceful options: (a) for QA sessions, stop this instance via Settings > uncheck 'Close to system tray' > 'Save settings', then re-run stop-bread.ps1; or use the tray icon's Exit menu; (b) run future sessions through start-bread.ps1, which applies a temporary closeToTray=false override (restored by -RestoreProfile). Use stop-bread.ps1 -Force only with explicit permission." -f $ProcessId, $TimeoutSeconds)
            }
            throw ("Bread process {0} did not exit within {1} s after WM_CLOSE. Check for a modal dialog or unsaved-changes prompt with capture-window.ps1/get-ui-tree.ps1 first. Re-run stop-bread.ps1 with -Force only with explicit permission; unsaved work may be lost." -f $ProcessId, $TimeoutSeconds)
        }
        $alreadyGone = $false
        try {
            Stop-Process -Id $ProcessId -Force -ErrorAction Stop
        }
        catch {
            if ($null -ne (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { throw }
            # Process exited between the wait loop and Stop-Process; it was not force-killed by us.
            $alreadyGone = $true
        }
        if ($alreadyGone) {
            $graceful = $true
        }
        else {
            $deadline2 = (Get-Date).AddSeconds(10)
            while ((Get-Date) -lt $deadline2) {
                if ($null -eq (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) { break }
                Start-Sleep -Milliseconds 200
            }
            if ($null -ne (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) {
                throw "Process $ProcessId is still running after Stop-Process -Force."
            }
            $forced = $true
        }
    }
}

$others = @(Get-Process -Name 'Bread', 'Bread.Desktop' -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $ProcessId })
$restoreInfo = $null

if ($RestoreProfile) {
    if ($null -eq $session) {
        throw '-RestoreProfile requires a session.json from start-bread.ps1; pass -SessionDir.'
    }
    if ($others.Count -gt 0) {
        throw ("Cannot restore the profile while other Bread process(es) are running: {0}. Close them first; otherwise their state could be overwritten." -f (($others | ForEach-Object { $_.Id }) -join ', '))
    }
    $expectedProfilePath = [IO.Path]::GetFullPath((Get-BreadProfileDir)).TrimEnd('\')
    $profilePath = [IO.Path]::GetFullPath([string]$session.profile.path).TrimEnd('\')
    if ($profilePath -ine $expectedProfilePath) {
        throw "session.json profile.path '$profilePath' does not match the Bread profile directory '$expectedProfilePath'; refusing to restore."
    }
    $profileExisted = [bool]$session.profile.existed
    $backupDir = $session.profile.backupDir
    if ($profileExisted) {
        if (-not $backupDir) { throw 'session.json does not record a profile backup directory; refusing to restore.' }
        $backupFull = [IO.Path]::GetFullPath([string]$backupDir).TrimEnd('\')
        $sessionFull = [IO.Path]::GetFullPath($resolvedSessionDir).TrimEnd('\')
        if (-not $backupFull.StartsWith($sessionFull + '\', [StringComparison]::OrdinalIgnoreCase)) {
            throw "Profile backup directory '$backupFull' is not inside the session directory '$sessionFull'; refusing to restore."
        }
        if (-not (Test-Path -LiteralPath $backupFull)) {
            throw "Profile backup directory is missing: $backupFull"
        }
        $backupDir = $backupFull
    }

    $afterDir = $null
    if (Test-Path -LiteralPath $profilePath) {
        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $afterDir = Join-Path $resolvedSessionDir ("profile-after-session-{0}" -f $stamp)
        $n = 1
        while (Test-Path -LiteralPath $afterDir) {
            $afterDir = Join-Path $resolvedSessionDir ("profile-after-session-{0}-{1}" -f $stamp, $n)
            $n++
        }
        Move-BreadDirectory -Source $profilePath -Destination $afterDir
    }

    if ($profileExisted) {
        [void](New-Item -ItemType Directory -Path $profilePath -Force)
        foreach ($item in (Get-ChildItem -LiteralPath ([string]$backupDir) -Force)) {
            Copy-Item -LiteralPath $item.FullName -Destination $profilePath -Recurse -Force
        }
    }

    $restoredFileCount = 0
    if (Test-Path -LiteralPath $profilePath) {
        $restoredFileCount = @(Get-ChildItem -LiteralPath $profilePath -Recurse -Force -File -ErrorAction SilentlyContinue).Count
    }
    $matchesBefore = $null
    $beforePath = [string]$session.profile.beforeManifestPath
    if ($profileExisted -and $beforePath -and (Test-Path -LiteralPath $beforePath)) {
        $before = @(Get-Content -LiteralPath $beforePath -Raw | ConvertFrom-Json)
        $afterManifest = @(Get-BreadProfileManifest -ProfileDir $profilePath)
        $matchesBefore = Compare-BreadManifestContent -Before $before -After $afterManifest
    }
    elseif (-not $profileExisted) {
        $matchesBefore = -not (Test-Path -LiteralPath $profilePath)
    }

    $restoreInfo = [ordered]@{
        restoredUtc = (Get-Date).ToUniversalTime().ToString('o')
        profilePath = $profilePath
        profileExistedBefore = $profileExisted
        backupDir = if ($profileExisted) { [string]$backupDir } else { $null }
        currentProfileMovedTo = $afterDir
        restoredFileCount = $restoredFileCount
        matchesBeforeManifest = $matchesBefore
    }
}

$stopInfo = [ordered]@{
    stoppedUtc = (Get-Date).ToUniversalTime().ToString('o')
    processId = if ($ProcessId -gt 0) { $ProcessId } else { $null }
    alreadyExited = $alreadyExited
    graceful = $graceful
    forced = $forced
}

if ($null -ne $session) {
    $session | Add-Member -NotePropertyName stop -NotePropertyValue ([pscustomobject]$stopInfo) -Force
    if ($null -ne $restoreInfo) {
        $session | Add-Member -NotePropertyName restore -NotePropertyValue ([pscustomobject]$restoreInfo) -Force
    }
    $newStatus = if ($null -ne $restoreInfo) { 'stopped-and-restored' } else { 'stopped' }
    try {
        $session | Add-Member -NotePropertyName status -NotePropertyValue $newStatus -Force
        Save-BreadSession -SessionDir $resolvedSessionDir -Session $session
    }
    catch {
        Write-Output "WARNING=Could not update session.json: $($_.Exception.Message)"
    }
}

Write-Output "PROCESS_ID=$ProcessId"
Write-Output "ALREADY_EXITED=$alreadyExited"
Write-Output "GRACEFUL=$graceful"
Write-Output "FORCED=$forced"
Write-Output "OTHER_BREAD_PIDS=$(@($others | ForEach-Object { $_.Id }) -join ',')"
Write-Output "PROFILE_RESTORED=$($null -ne $restoreInfo)"
if ($null -ne $restoreInfo) {
    Write-Output "PROFILE_PATH=$($restoreInfo.profilePath)"
    Write-Output "PROFILE_EXISTED_BEFORE=$($restoreInfo.profileExistedBefore)"
    Write-Output "PROFILE_RESTORED_FILE_COUNT=$($restoreInfo.restoredFileCount)"
    Write-Output "PROFILE_MATCHES_BEFORE=$($restoreInfo.matchesBeforeManifest)"
    if ($restoreInfo.currentProfileMovedTo) { Write-Output "PROFILE_AFTER_SESSION_DIR=$($restoreInfo.currentProfileMovedTo)" }
}
if ($null -ne $session -and -not $RestoreProfile) {
    Write-Output "WARNING=The profile was NOT restored. Any settings the app saved during the session, plus any CloseToTray session override recorded in session.json, remain in '$($session.profile.path)'. With no Bread process running, run: stop-bread.ps1 -SessionDir `"$resolvedSessionDir`" -RestoreProfile"
}
if ($PrintJson) {
    Write-Output (([ordered]@{ stop = $stopInfo; restore = $restoreInfo }) | ConvertTo-Json -Depth 8)
}
if ($RestoreProfile -and $null -ne $restoreInfo -and $restoreInfo.matchesBeforeManifest -ne $true) {
    exit 3
}
exit 0
