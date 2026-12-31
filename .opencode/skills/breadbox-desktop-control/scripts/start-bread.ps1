# Launch Bread.exe for a QA session.
# Backs up %LocalAppData%\Bread before launch and writes session.json so that
# stop-bread.ps1 can close the app and restore the profile afterwards.
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$ExePath,
    [string]$SessionDir,
    [ValidateRange(1, 300)]
    [int]$WindowTimeoutSeconds = 30,
    [switch]$KeepCloseToTray,
    [switch]$PrintJson
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\breadbox-common.ps1"
Initialize-BreadDpiAwareness

function Get-BreadSettingValue {
    param($Object, [string]$Name)
    if ($null -eq $Object) { return $null }
    $prop = $Object.PSObject.Properties[$Name]
    if ($null -eq $prop) { return $null }
    return $prop.Value
}

if (-not [Environment]::UserInteractive) {
    throw 'No interactive desktop session is available; cannot launch the WPF app from a non-interactive context.'
}

$existing = @(Get-Process -Name 'Bread', 'Bread.Desktop' -ErrorAction SilentlyContinue)
if ($existing.Count -gt 0) {
    throw ("Bread is already running (PIDs: {0}). Refusing to launch a second instance; close it first (stop-bread.ps1) or use the running instance." -f (($existing | ForEach-Object { $_.Id }) -join ', '))
}

if ($ExePath) {
    if (-not (Test-Path -LiteralPath $ExePath)) { throw "Executable not found: $ExePath" }
    $fullExe = (Resolve-Path -LiteralPath $ExePath).Path
    if ([IO.Path]::GetFileName($fullExe) -ine 'Bread.exe') { throw "Refusing to launch a file that is not Bread.exe: $fullExe" }
    $file = Get-Item -LiteralPath $fullExe
    $exe = [pscustomobject]@{
        Path = $fullExe
        Configuration = $Configuration
        Length = $file.Length
        LastWriteTimeUtc = $file.LastWriteTimeUtc.ToString('o')
        Sha256 = (Get-FileHash -LiteralPath $fullExe -Algorithm SHA256).Hash
    }
}
else {
    $exe = Resolve-BreadExe -Configuration $Configuration -RequireExists
}

$sessionDir = New-BreadSessionDir -Requested $SessionDir
$profileDir = Get-BreadProfileDir
$profileExisted = Test-Path -LiteralPath $profileDir
$backupDir = Join-Path $sessionDir 'profile-backup'
$manifestBeforePath = Join-Path $sessionDir 'profile-manifest-before.json'
$backupCount = 0
$beforeManifest = @()

if ($profileExisted) {
    [void](New-Item -ItemType Directory -Path $backupDir -Force)
    foreach ($item in (Get-ChildItem -LiteralPath $profileDir -Force)) {
        Copy-Item -LiteralPath $item.FullName -Destination $backupDir -Recurse -Force
    }
    $beforeManifest = @(Get-BreadProfileManifest -ProfileDir $profileDir)
    $backupCount = @(Get-ChildItem -LiteralPath $backupDir -Recurse -Force -File -ErrorAction SilentlyContinue).Count
    $manifestJson = ConvertTo-Json -InputObject @($beforeManifest) -Depth 5
    if ($beforeManifest.Count -eq 0) { $manifestJson = '[]' }
    Set-Content -LiteralPath $manifestBeforePath -Value $manifestJson -Encoding UTF8
}

$settingsSnapshot = $null
$settingsPath = Join-Path $profileDir 'settings.json'
if (Test-Path -LiteralPath $settingsPath) {
    try {
        $rawSettings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json
        $general = Get-BreadSettingValue $rawSettings 'general'
        $input = Get-BreadSettingValue $rawSettings 'input'
        $setup = Get-BreadSettingValue $rawSettings 'setup'
        $update = Get-BreadSettingValue $rawSettings 'update'
        $hotkeys = Get-BreadSettingValue $rawSettings 'hotkeys'
        $settingsSnapshot = [ordered]@{
            path = $settingsPath
            sha256 = (Get-FileHash -LiteralPath $settingsPath -Algorithm SHA256).Hash
            general = [ordered]@{
                startWithWindows = Get-BreadSettingValue $general 'startWithWindows'
                startMinimized = Get-BreadSettingValue $general 'startMinimized'
                theme = Get-BreadSettingValue $general 'theme'
            }
            input = [ordered]@{
                startCaptureOnStartup = Get-BreadSettingValue $input 'startCaptureOnStartup'
            }
            setup = [ordered]@{
                completed = Get-BreadSettingValue $setup 'completed'
                scenario = Get-BreadSettingValue $setup 'scenario'
                keyboardBlockingEnabled = Get-BreadSettingValue $setup 'keyboardBlockingEnabled'
                integrationsEnabled = Get-BreadSettingValue $setup 'integrationsEnabled'
            }
            update = [ordered]@{
                checkOnStartup = Get-BreadSettingValue $update 'checkOnStartup'
            }
            hotkeys = [ordered]@{
                enabled = Get-BreadSettingValue $hotkeys 'enabled'
            }
        }
    }
    catch {
        $settingsSnapshot = [ordered]@{ path = $settingsPath; error = $_.Exception.Message }
    }
}

# With General.CloseToTray=true, a normal WM_CLOSE only hides Bread to the tray and the process
# keeps running, so the QA session could not be closed gracefully by stop-bread.ps1. Unless the
# caller explicitly wants to test that behavior (-KeepCloseToTray), set closeToTray=false in the
# working profile for this session only. The backup above keeps the original value and
# stop-bread.ps1 -RestoreProfile puts it back (verified by hash).
$profileOverrides = [ordered]@{}
$overrideNote = $null
$overrideApplied = $false
if ($profileExisted -and -not $KeepCloseToTray -and (Test-Path -LiteralPath $settingsPath)) {
    try {
        $liveRaw = [System.IO.File]::ReadAllText($settingsPath)
        $liveSettings = $liveRaw | ConvertFrom-Json
        $liveGeneral = Get-BreadSettingValue $liveSettings 'general'
        if ($null -eq $liveGeneral) {
            $profileOverrides['general.closeToTray'] = [ordered]@{ applied = $false; reason = 'settings.json has no general section; left unchanged' }
        }
        else {
            $originalCloseToTray = Get-BreadSettingValue $liveGeneral 'closeToTray'
            if ($null -eq $originalCloseToTray) { $originalCloseToTray = $true } # AppSettings default is true
            if ($originalCloseToTray -eq $true) {
                if ($liveRaw -notmatch '"closeToTray"\s*:\s*true') {
                    throw 'settings.json reported closeToTray=true but the literal value could not be located for a targeted edit.'
                }
                $updatedRaw = ([regex]'("closeToTray"\s*:\s*)true').Replace($liveRaw, '${1}false', 1)
                if ($updatedRaw -eq $liveRaw) {
                    # The guard above is case-insensitive but this replacement is case-sensitive;
                    # do not write/record an "applied" override when nothing actually changed.
                    throw 'settings.json reported closeToTray=true but no exact "closeToTray": true literal was found (key casing may differ); settings.json was left unchanged.'
                }
                # Targeted text edit keeps the rest of settings.json content identical apart from the value.
                [System.IO.File]::WriteAllText($settingsPath, $updatedRaw, [System.Text.UTF8Encoding]::new($false))
                $profileOverrides['general.closeToTray'] = [ordered]@{
                    applied = $true
                    original = $true
                    sessionValue = $false
                    appliedUtc = (Get-Date).ToUniversalTime().ToString('o')
                    reason = 'Temporary session override so WM_CLOSE exits Bread gracefully (otherwise it only hides to the tray). The pre-session backup keeps closeToTray=true; restore it with stop-bread.ps1 -RestoreProfile.'
                }
                $overrideNote = 'general.closeToTray: true -> false'
                $overrideApplied = $true
            }
            else {
                $profileOverrides['general.closeToTray'] = [ordered]@{ applied = $false; original = $originalCloseToTray; reason = 'Nothing to override' }
            }
        }
    }
    catch {
        $profileOverrides['general.closeToTray'] = [ordered]@{ applied = $false; error = $_.Exception.Message }
    }
}

$sessionId = $null
try { $sessionId = (Get-Process -Id $PID).SessionId } catch { }
$screens = @()
try { $screens = @(Get-BreadScreenSummary) } catch { }

$session = [ordered]@{
    schemaVersion = 1
    status = 'prepared'
    createdUtc = (Get-Date).ToUniversalTime().ToString('o')
    sessionDir = $sessionDir
    configuration = $Configuration
    exe = [ordered]@{
        path = $exe.Path
        length = $exe.Length
        lastWriteTimeUtc = $exe.LastWriteTimeUtc
        sha256 = $exe.Sha256
    }
    processId = $null
    window = $null
    windowFound = $false
    profile = [ordered]@{
        path = $profileDir
        existed = $profileExisted
        backupDir = if ($profileExisted) { $backupDir } else { $null }
        backupFileCount = $backupCount
        beforeManifestPath = if ($profileExisted) { $manifestBeforePath } else { $null }
        beforeFileCount = $beforeManifest.Count
        beforeManifest = $beforeManifest
    }
    environment = [ordered]@{
        userInteractive = [Environment]::UserInteractive
        sessionId = $sessionId
        machineName = $env:COMPUTERNAME
        userName = $env:USERNAME
        screens = $screens
        powershellVersion = $PSVersionTable.PSVersion.ToString()
    }
    preLaunchSettings = $settingsSnapshot
    profileOverrides = $profileOverrides
    launch = $null
    stop = $null
    restore = $null
    error = $null
}

Save-BreadSession -SessionDir $sessionDir -Session $session

$proc = $null
try {
    $startedAt = Get-Date
    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $exe.Path
    $psi.WorkingDirectory = Split-Path -Parent $exe.Path
    $psi.UseShellExecute = $false
    $proc = [System.Diagnostics.Process]::Start($psi)
    if ($null -eq $proc) { throw 'Process.Start returned null.' }

    $session.processId = $proc.Id
    $session.status = 'launching'
    Save-BreadSession -SessionDir $sessionDir -Session $session

    $window = $null
    $deadline = $startedAt.AddSeconds($WindowTimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 250
        $proc.Refresh()
        if ($proc.HasExited) {
            throw ("Bread exited during startup with exit code {0}. Inspect the session profile/crash logs. If this session applied the CloseToTray override, start-bread attempts to restore the profile backup; verify with stop-bread.ps1 -SessionDir '{1}' -RestoreProfile before running start-bread.ps1 again (otherwise the next session would back up the overridden profile)." -f $proc.ExitCode, $sessionDir)
        }
        $candidate = Get-BreadWindowInfo -ProcessId $proc.Id
        if ($null -ne $candidate -and $candidate.Width -gt 0 -and $candidate.Height -gt 0 -and -not $candidate.Minimized) {
            $window = $candidate
            break
        }
        if ($null -ne $candidate -and $null -eq $window) { $window = $candidate }
    }

    $proc.Refresh()
    if ($proc.HasExited) {
        throw ("Bread exited during startup with exit code {0}." -f $proc.ExitCode)
    }

    $windowFound = ($null -ne $window -and $window.Width -gt 0 -and $window.Height -gt 0 -and -not $window.Minimized)
    $session.window = $window
    $session.windowFound = $windowFound
    $session.status = 'running'
    $session.launch = [ordered]@{
        startedUtc = $startedAt.ToUniversalTime().ToString('o')
        windowWaitSeconds = $WindowTimeoutSeconds
        windowDetected = ($null -ne $window)
        windowFound = $windowFound
    }
    Save-BreadSession -SessionDir $sessionDir -Session $session

    Write-Output "SESSION_DIR=$sessionDir"
    Write-Output "PROCESS_ID=$($proc.Id)"
    Write-Output "EXE_PATH=$($exe.Path)"
    Write-Output "WINDOW_FOUND=$windowFound"
    if ($null -ne $window) {
        Write-Output "WINDOW_HANDLE=$($window.HandleHex)"
        Write-Output "WINDOW_TITLE=$($window.Title)"
        Write-Output "WINDOW_CLASS=$($window.ClassName)"
        Write-Output "WINDOW_RECT=$($window.X),$($window.Y),$($window.Width),$($window.Height)"
        Write-Output "WINDOW_CLIENT_SIZE=$($window.ClientWidth)x$($window.ClientHeight)"
        Write-Output "WINDOW_DPI=$($window.Dpi) (scale $($window.ScalePercent)%)"
        Write-Output "WINDOW_MINIMIZED=$($window.Minimized)"
    }
    Write-Output "PROFILE_DIR=$profileDir"
    Write-Output "PROFILE_EXISTED=$profileExisted"
    if ($profileExisted) { Write-Output "PROFILE_BACKUP=$backupDir" }
    if ($null -ne $overrideNote) {
        Write-Output "PROFILE_OVERRIDE=$overrideNote (session-only; restore with stop-bread.ps1 -RestoreProfile)"
    }
    else {
        $overrideInfo = $profileOverrides['general.closeToTray']
        if ($null -ne $overrideInfo -and $overrideInfo.Contains('error')) {
            Write-Output "WARNING=Could not apply the CloseToTray session override: $($overrideInfo['error'])"
        }
    }
    if (-not $windowFound) {
        Write-Output 'WARNING=No normal visible window detected within the timeout. The process is running; it may have started minimized to tray, shown a dialog, or failed to create its window. Use get-ui-tree.ps1/capture-window.ps1 to inspect.'
    }
    if ($PrintJson) { Write-Output ($session | ConvertTo-Json -Depth 14) }
    exit 0
}
catch {
    $message = $_.Exception.Message
    $session.status = 'failed'
    $session.error = $message
    if ($null -ne $proc) {
        try { $session.launch = [ordered]@{ startedUtc = $startedAt.ToUniversalTime().ToString('o'); windowWaitSeconds = $WindowTimeoutSeconds; error = $message } } catch { }
    }

    $rollbackSucceeded = $false
    $rollbackError = $null
    $rollbackArchive = $null
    $overrideProcessStillRunning = $false
    if ($overrideApplied) {
        $procGone = ($null -eq $proc)
        if ($null -ne $proc) {
            try { $proc.Refresh(); $procGone = $proc.HasExited } catch { $procGone = $false }
        }
        if ($procGone) {
            try {
                if (-not (Test-Path -LiteralPath $backupDir)) {
                    throw "Profile backup directory is missing: $backupDir"
                }
                if (Test-Path -LiteralPath $profileDir) {
                    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
                    $rollbackArchive = Join-Path $sessionDir ("profile-after-failed-launch-{0}" -f $stamp)
                    $n = 1
                    while (Test-Path -LiteralPath $rollbackArchive) {
                        $rollbackArchive = Join-Path $sessionDir ("profile-after-failed-launch-{0}-{1}" -f $stamp, $n)
                        $n++
                    }
                    Move-BreadDirectory -Source $profileDir -Destination $rollbackArchive
                }
                [void](New-Item -ItemType Directory -Path $profileDir -Force)
                foreach ($item in (Get-ChildItem -LiteralPath $backupDir -Force)) {
                    Copy-Item -LiteralPath $item.FullName -Destination $profileDir -Recurse -Force
                }
                $profileOverrides['general.closeToTray']['revertedAfterFailedLaunch'] = $true
                $profileOverrides['general.closeToTray']['revertedUtc'] = (Get-Date).ToUniversalTime().ToString('o')
                $profileOverrides['general.closeToTray']['failedLaunchProfileArchive'] = $rollbackArchive
                $rollbackSucceeded = $true
            }
            catch {
                $rollbackError = $_.Exception.Message
                $profileOverrides['general.closeToTray']['revertedAfterFailedLaunch'] = $false
            }
        }
        else {
            $overrideProcessStillRunning = $true
        }
    }

    try { Save-BreadSession -SessionDir $sessionDir -Session $session } catch { }
    Write-Output "SESSION_DIR=$sessionDir"
    if ($null -ne $proc) { Write-Output "PROCESS_ID=$($proc.Id)" }
    Write-Output "ERROR=$message"
    if ($overrideApplied) {
        if ($rollbackSucceeded) {
            Write-Output 'PROFILE_OVERRIDE_REVERTED=True'
            Write-Output "PROFILE_RESTORED_FROM_BACKUP=$backupDir"
            if ($rollbackArchive) { Write-Output "PROFILE_AFTER_FAILED_LAUNCH_DIR=$rollbackArchive" }
        }
        elseif ($rollbackError) {
            Write-Output 'PROFILE_OVERRIDE_REVERTED=False'
            Write-Output "WARNING=Could not automatically restore the profile after the failed launch: $rollbackError. Backup: '$backupDir'. Run stop-bread.ps1 -SessionDir '$sessionDir' -RestoreProfile after checking the profile."
        }
        elseif ($overrideProcessStillRunning) {
            Write-Output 'PROFILE_OVERRIDE_REMAINS=general.closeToTray=false'
            Write-Output "WARNING=Bread process $($proc.Id) is still running with the session-only CloseToTray override in place. Stop it and restore the profile with: stop-bread.ps1 -SessionDir '$sessionDir' -RestoreProfile"
        }
    }
    exit 1
}
