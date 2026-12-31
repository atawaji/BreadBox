# Read-only environment check for the BreadBox desktop-control skill.
# It never launches Bread and never edits app data.
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\breadbox-common.ps1"
Initialize-BreadDpiAwareness

$repo = Get-BreadRepoRoot
$exe = Resolve-BreadExe -Configuration $Configuration
$profileDir = Get-BreadProfileDir
$existing = @(Get-Process -Name 'Bread', 'Bread.Desktop' -ErrorAction SilentlyContinue)
$uiaOk = $false
try {
    Initialize-BreadUIAutomation
    $root = [System.Windows.Automation.AutomationElement]::RootElement
    $uiaOk = ($null -ne $root)
}
catch { $uiaOk = $false }

$drawingOk = $false
try {
    Add-Type -AssemblyName System.Drawing
    Add-Type -AssemblyName System.Windows.Forms
    $drawingOk = ($null -ne [System.Drawing.Bitmap] -and $null -ne [System.Windows.Forms.Screen]::PrimaryScreen)
}
catch { $drawingOk = $false }

$sessionId = $null
try { $sessionId = (Get-Process -Id $PID).SessionId } catch { }
$foreground = [BreadNative]::GetForegroundWindow()
$fgTitle = ''
if ($foreground -ne [IntPtr]::Zero) { $fgTitle = [BreadNative]::GetWindowTitle($foreground) }
$dpiAwareness = [BreadNative]::GetDpiAwarenessName()
$screens = @()
$screenSummaryError = $null
try { $screens = @(Get-BreadScreenSummary) } catch { $screenSummaryError = $_.Exception.Message }

$result = [ordered]@{
    checkedUtc = (Get-Date).ToUniversalTime().ToString('o')
    repoRoot = $repo
    powershellVersion = $PSVersionTable.PSVersion.ToString()
    dpiAwareness = $dpiAwareness
    userInteractive = [Environment]::UserInteractive
    sessionId = $sessionId
    machineName = $env:COMPUTERNAME
    userName = $env:USERNAME
    foregroundWindowTitle = $fgTitle
    screens = $screens
    screenSummaryError = $screenSummaryError
    exe = if ($null -eq $exe) { $null } else { [ordered]@{ path = $exe.Path; length = $exe.Length; lastWriteTimeUtc = $exe.LastWriteTimeUtc; sha256 = $exe.Sha256 } }
    profileDir = $profileDir
    profileExists = (Test-Path -LiteralPath $profileDir)
    runningBreadPids = @($existing | ForEach-Object { $_.Id })
    uiautomationAvailable = $uiaOk
    screenCaptureAvailable = $drawingOk
}

$lines = @(
    "CHECKED_UTC=$($result.checkedUtc)",
    "REPO_ROOT=$($result.repoRoot)",
    "POWERSHELL=$($result.powershellVersion)",
    "DPI_AWARENESS=$dpiAwareness",
    "USER_INTERACTIVE=$($result.userInteractive)",
    "SESSION_ID=$($result.sessionId)",
    "MACHINE=$($result.machineName)",
    "USER=$($result.userName)",
    "FOREGROUND_WINDOW=$($result.foregroundWindowTitle)",
    "SCREEN_COUNT=$(@($result.screens).Count)",
    "SCREEN_SUMMARY_ERROR=$(if ($screenSummaryError) { $screenSummaryError } else { '' })",
    "UIAUTOMATION_AVAILABLE=$uiaOk",
    "SCREEN_CAPTURE_AVAILABLE=$drawingOk",
    "EXE_FOUND=$($null -ne $exe)",
    "EXE_PATH=$(if ($exe) { $exe.Path } else { '' })",
    "PROFILE_DIR=$profileDir",
    "PROFILE_EXISTS=$($result.profileExists)",
    "RUNNING_BREAD_PIDS=$(@($existing | ForEach-Object { $_.Id }) -join ',')"
)
foreach ($line in $lines) { Write-Output $line }
if (-not $uiaOk -or -not $drawingOk -or -not [Environment]::UserInteractive -or @($screens).Count -eq 0) {
    Write-Output 'RESULT=BLOCKED (missing interactive desktop, UI Automation, or screen-capture capability)'
    exit 2
}
Write-Output 'RESULT=OK'
exit 0
