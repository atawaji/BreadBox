# Shared helpers for the BreadBox desktop-control scripts.
# Dot-source this file from scripts in this directory:
#   . "$PSScriptRoot\breadbox-common.ps1"

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$script:BreadScriptsRoot = $PSScriptRoot

if (-not ('BreadNative' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class BreadNative
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left; public int Top; public int Right; public int Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int X; public int Y; }

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32.dll")]
    public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    public static extern bool BringWindowToTop(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool IsZoomed(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);
    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool SetCursorPos(int X, int Y);
    [DllImport("user32.dll")]
    public static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);
    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int maxCount);
    [DllImport("user32.dll")]
    public static extern int GetWindowTextLength(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);
    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")]
    public static extern int GetSystemMetrics(int nIndex);
    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll")]
    public static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]
    public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("user32.dll")]
    public static extern uint MapVirtualKey(uint uCode, uint uMapType);
    [DllImport("user32.dll")]
    public static extern IntPtr GetThreadDpiAwarenessContext();
    [DllImport("user32.dll")]
    public static extern bool AreDpiAwarenessContextsEqual(IntPtr dpiContextA, IntPtr dpiContextB);
    [DllImport("user32.dll")]
    public static extern int GetAwarenessFromDpiAwarenessContext(IntPtr value);

    public static string GetDpiAwarenessName()
    {
        try
        {
            IntPtr ctx = GetThreadDpiAwarenessContext();
            if (AreDpiAwarenessContextsEqual(ctx, new IntPtr(-4))) return "PerMonitorV2";
            int awareness = GetAwarenessFromDpiAwarenessContext(ctx);
            if (awareness == 2) return "PerMonitor";
            if (awareness == 1) return "SystemAware";
            if (awareness == 0) return "Unaware";
            return "Unknown(" + awareness + ")";
        }
        catch
        {
            return "Unavailable";
        }
    }

    public static IntPtr[] GetProcessTopLevelWindows(uint processId)
    {
        List<IntPtr> result = new List<IntPtr>();
        EnumWindows(delegate(IntPtr hWnd, IntPtr lParam)
        {
            uint pid;
            GetWindowThreadProcessId(hWnd, out pid);
            if (pid == processId) result.Add(hWnd);
            return true;
        }, IntPtr.Zero);
        return result.ToArray();
    }

    public static string GetWindowTitle(IntPtr hWnd)
    {
        int len = GetWindowTextLength(hWnd);
        if (len <= 0) return string.Empty;
        StringBuilder sb = new StringBuilder(len + 1);
        GetWindowText(hWnd, sb, sb.Capacity);
        return sb.ToString();
    }

    public static string GetWindowClass(IntPtr hWnd)
    {
        StringBuilder sb = new StringBuilder(256);
        int len = GetClassName(hWnd, sb, sb.Capacity);
        return len > 0 ? sb.ToString() : string.Empty;
    }

    public static bool ForceForeground(IntPtr hWnd)
    {
        if (hWnd == IntPtr.Zero) return false;
        if (GetForegroundWindow() == hWnd) return true;
        uint fgPid;
        IntPtr fg = GetForegroundWindow();
        uint fgThread = fg == IntPtr.Zero ? 0u : GetWindowThreadProcessId(fg, out fgPid);
        uint curThread = GetCurrentThreadId();
        bool attached = false;
        try
        {
            if (fgThread != 0u && fgThread != curThread)
            {
                attached = AttachThreadInput(curThread, fgThread, true);
            }
            // Only restore when minimized; SW_RESTORE on a maximized window un-maximizes it.
            if (IsIconic(hWnd)) ShowWindow(hWnd, 9); // SW_RESTORE
            BringWindowToTop(hWnd);
            SetForegroundWindow(hWnd);
        }
        finally
        {
            if (attached) AttachThreadInput(curThread, fgThread, false);
        }
        return GetForegroundWindow() == hWnd;
    }

    public static void SendVirtualKey(int vk, bool down)
    {
        byte scan = (byte)MapVirtualKey((uint)vk, 0);
        uint flags = down ? 0u : 2u; // KEYEVENTF_KEYUP
        bool extended = vk == 0x21 || vk == 0x22 || vk == 0x23 || vk == 0x24 ||
                        vk == 0x25 || vk == 0x26 || vk == 0x27 || vk == 0x28 ||
                        vk == 0x2D || vk == 0x2E || vk == 0x90 || vk == 0x2C ||
                        vk == 0x5B || vk == 0x5C || vk == 0x5D;
        if (extended) flags |= 1u; // KEYEVENTF_EXTENDEDKEY
        keybd_event((byte)vk, scan, flags, UIntPtr.Zero);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Explicit)]
    private struct INPUTUNION { [FieldOffset(0)] public MOUSEINPUT mi; [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public INPUTUNION u; }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    public static void SendUnicodeChar(char ch)
    {
        INPUT[] inputs = new INPUT[2];
        inputs[0].type = 1; // INPUT_KEYBOARD
        inputs[0].u.ki.wVk = 0;
        inputs[0].u.ki.wScan = (ushort)ch;
        inputs[0].u.ki.dwFlags = 0x0004; // KEYEVENTF_UNICODE
        inputs[0].u.ki.time = 0;
        inputs[0].u.ki.dwExtraInfo = IntPtr.Zero;
        inputs[1].type = 1;
        inputs[1].u.ki.wVk = 0;
        inputs[1].u.ki.wScan = (ushort)ch;
        inputs[1].u.ki.dwFlags = 0x0004 | 0x0002; // UNICODE | KEYUP
        inputs[1].u.ki.time = 0;
        inputs[1].u.ki.dwExtraInfo = IntPtr.Zero;
        SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
    }
}
'@
}

function Initialize-BreadDpiAwareness {
    # Best-effort: request Per-Monitor-V2 so screen/window coordinates and mouse clicks agree
    # with UI Automation rectangles on scaled displays. Under pwsh 7.7.1 the host process
    # starts SystemAware and Windows refuses to upgrade it in-process (access denied), so the
    # actual state can be SystemAware; check-desktop.ps1 reports it as DPI_AWARENESS.
    try { [void][BreadNative]::SetProcessDpiAwarenessContext([IntPtr](-4)) } catch { }
    try { [void][BreadNative]::SetProcessDPIAware() } catch { }
}

function Initialize-BreadUIAutomation {
    Add-Type -AssemblyName UIAutomationClient -ErrorAction Stop
    Add-Type -AssemblyName UIAutomationTypes -ErrorAction Stop
}

function Get-BreadRepoRoot {
    return (Resolve-Path -LiteralPath (Join-Path $script:BreadScriptsRoot '..\..\..\..')).Path
}

function Get-BreadProfileDir {
    return (Join-Path $env:LOCALAPPDATA 'Bread')
}

function Resolve-BreadExe {
    param(
        [string]$Configuration = 'Release',
        [switch]$RequireExists
    )

    $repo = Get-BreadRepoRoot
    $bin = Join-Path $repo 'src\Bread.Desktop\bin'
    $roots = @(
        (Join-Path $bin $Configuration),
        (Join-Path $bin (Join-Path 'x64' $Configuration)),
        (Join-Path $bin (Join-Path 'ARM64' $Configuration)),
        (Join-Path $bin (Join-Path 'x86' $Configuration))
    )
    $found = @()
    foreach ($root in $roots) {
        if (Test-Path -LiteralPath $root) {
            $found += @(Get-ChildItem -LiteralPath $root -Recurse -Filter 'Bread.exe' -File -ErrorAction SilentlyContinue)
        }
    }
    if ($found.Count -eq 0 -and (Test-Path -LiteralPath $bin)) {
        $found = @(Get-ChildItem -LiteralPath $bin -Recurse -Filter 'Bread.exe' -File -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match "\\$([regex]::Escape($Configuration))\\" })
    }
    if ($found.Count -eq 0) {
        if ($RequireExists) {
            throw "Bread.exe for configuration '$Configuration' was not found under $bin. Build it first with breadbox-build/scripts/build-bread.ps1."
        }
        return $null
    }

    $exe = $found | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    return [pscustomobject]@{
        Path = $exe.FullName
        Configuration = $Configuration
        Length = $exe.Length
        LastWriteTimeUtc = $exe.LastWriteTimeUtc.ToString('o')
        Sha256 = (Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash
    }
}

function New-BreadSessionDir {
    param([string]$Requested)

    $root = if ($env:BREAD_QA_ROOT) { $env:BREAD_QA_ROOT } else { 'C:\Temp\opencode\bread-qa' }
    if ($Requested) {
        $dir = [IO.Path]::GetFullPath($Requested)
        if (Test-Path -LiteralPath $dir) {
            if (Test-Path -LiteralPath (Join-Path $dir 'session.json')) {
                throw "Session directory already contains a session.json: $dir"
            }
            $existingItems = @(Get-ChildItem -LiteralPath $dir -Force -ErrorAction SilentlyContinue)
            if ($existingItems.Count -gt 0) {
                throw "Session directory already exists and is not empty (no session.json): $dir. Choose a new -SessionDir or remove the stale contents first."
            }
        }
        [void](New-Item -ItemType Directory -Path $dir -Force)
    }
    else {
        $stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
        $dir = Join-Path $root $stamp
        $n = 1
        while (Test-Path -LiteralPath $dir) {
            $dir = Join-Path $root ("{0}-{1}" -f $stamp, $n)
            $n++
        }
        [void](New-Item -ItemType Directory -Path $dir -Force)
    }
    [void](New-Item -ItemType Directory -Path (Join-Path $dir 'captures') -Force)
    return $dir
}

function Get-BreadSession {
    param([string]$SessionDir)
    if (-not $SessionDir) { $SessionDir = $env:BREAD_QA_SESSION }
    if (-not $SessionDir) { throw 'No session specified. Pass -SessionDir (or set BREAD_QA_SESSION), or pass -ProcessId.' }
    $full = [IO.Path]::GetFullPath($SessionDir)
    $path = Join-Path $full 'session.json'
    if (-not (Test-Path -LiteralPath $path)) { throw "session.json not found in '$full'." }
    $session = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
    return [pscustomobject]@{
        SessionDir = $full
        Session = $session
        SessionJsonPath = $path
    }
}

function Resolve-BreadContext {
    param(
        [string]$SessionDir,
        [int]$ProcessId = 0
    )

    $resolvedSessionDir = $null
    $session = $null
    $sessionJsonPath = $null
    if ($ProcessId -le 0 -or $SessionDir) {
        $s = Get-BreadSession -SessionDir $SessionDir
        $resolvedSessionDir = $s.SessionDir
        $session = $s.Session
        $sessionJsonPath = $s.SessionJsonPath
        if ($ProcessId -le 0) { $ProcessId = [int]$session.processId }
    }
    if ($ProcessId -le 0) { throw 'No Bread process ID is available. Pass -SessionDir or -ProcessId.' }

    $proc = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if ($null -eq $proc) {
        throw "Bread process $ProcessId is not running."
    }
    $isBread = $false
    try {
        if ($proc.ProcessName -eq 'Bread' -or $proc.ProcessName -eq 'Bread.Desktop') { $isBread = $true }
        elseif ($proc.Path -and ([IO.Path]::GetFileName($proc.Path) -ieq 'Bread.exe')) { $isBread = $true }
    }
    catch { }
    if (-not $isBread) {
        throw "Process $ProcessId ($($proc.ProcessName)) is not Bread.exe; refusing to operate on it."
    }

    return [pscustomobject]@{
        ProcessId = $ProcessId
        Process = $proc
        SessionDir = $resolvedSessionDir
        Session = $session
        SessionJsonPath = $sessionJsonPath
    }
}

function Get-BreadWindowInfo {
    param(
        [int]$ProcessId,
        [switch]$IncludeHidden
    )

    $proc = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if ($null -eq $proc) { return $null }

    $handles = New-Object System.Collections.Generic.List[IntPtr]
    $main = $proc.MainWindowHandle
    if ($main -ne [IntPtr]::Zero) { $handles.Add($main) }
    foreach ($h in [BreadNative]::GetProcessTopLevelWindows([uint32]$ProcessId)) {
        if ($h -ne [IntPtr]::Zero -and -not $handles.Contains($h)) { $handles.Add($h) }
    }

    $candidates = New-Object System.Collections.Generic.List[object]
    foreach ($h in $handles) {
        if (-not [BreadNative]::IsWindow($h)) { continue }
        $visible = [BreadNative]::IsWindowVisible($h)
        if (-not $IncludeHidden -and -not $visible) { continue }

        $rect = New-Object BreadNative+RECT
        [void][BreadNative]::GetWindowRect($h, [ref]$rect)
        $client = New-Object BreadNative+RECT
        [void][BreadNative]::GetClientRect($h, [ref]$client)
        $origin = New-Object BreadNative+POINT
        $origin.X = 0
        $origin.Y = 0
        [void][BreadNative]::ClientToScreen($h, [ref]$origin)
        $dpi = 0
        try { $dpi = [int][BreadNative]::GetDpiForWindow($h) } catch { }
        $scale = $null
        if ($dpi -gt 0) { $scale = [math]::Round($dpi / 96.0 * 100) }

        $candidates.Add([pscustomobject]@{
            Handle = $h.ToInt64()
            HandleHex = ('0x{0:X}' -f $h.ToInt64())
            Title = [BreadNative]::GetWindowTitle($h)
            ClassName = [BreadNative]::GetWindowClass($h)
            ProcessId = $ProcessId
            Visible = $visible
            Minimized = [BreadNative]::IsIconic($h)
            X = $rect.Left
            Y = $rect.Top
            Width = $rect.Right - $rect.Left
            Height = $rect.Bottom - $rect.Top
            ClientX = $origin.X
            ClientY = $origin.Y
            ClientWidth = $client.Right - $client.Left
            ClientHeight = $client.Bottom - $client.Top
            Dpi = $dpi
            ScalePercent = $scale
        })
    }

    if ($candidates.Count -eq 0) { return $null }
    # Prefer the largest non-minimized window; fall back to any sized window.
    $sized = @($candidates | Where-Object { $_.Width -gt 0 -and $_.Height -gt 0 -and -not $_.Minimized })
    if ($sized.Count -gt 0) {
        return ($sized | Sort-Object -Property @{ Expression = { $_.Width * $_.Height }; Descending = $true } | Select-Object -First 1)
    }
    return ($candidates | Select-Object -First 1)
}

function Get-BreadWindowList {
    param([int]$ProcessId)
    $proc = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if ($null -eq $proc) { return @() }
    $list = @()
    foreach ($h in [BreadNative]::GetProcessTopLevelWindows([uint32]$ProcessId)) {
        if (-not [BreadNative]::IsWindow($h)) { continue }
        $rect = New-Object BreadNative+RECT
        [void][BreadNative]::GetWindowRect($h, [ref]$rect)
        $list += [pscustomobject]@{
            Handle = $h.ToInt64()
            HandleHex = ('0x{0:X}' -f $h.ToInt64())
            Title = [BreadNative]::GetWindowTitle($h)
            ClassName = [BreadNative]::GetWindowClass($h)
            Visible = [BreadNative]::IsWindowVisible($h)
            Minimized = [BreadNative]::IsIconic($h)
            Width = $rect.Right - $rect.Left
            Height = $rect.Bottom - $rect.Top
        }
    }
    return $list
}

function Get-BreadProfileManifest {
    param([string]$ProfileDir)
    if (-not (Test-Path -LiteralPath $ProfileDir)) { return @() }
    $base = (Resolve-Path -LiteralPath $ProfileDir).Path.TrimEnd('\')
    $items = @()
    foreach ($file in (Get-ChildItem -LiteralPath $base -Recurse -Force -File -ErrorAction SilentlyContinue | Sort-Object FullName)) {
        $rel = $file.FullName.Substring($base.Length).TrimStart('\')
        $items += [pscustomobject]@{
            relativePath = $rel
            length = $file.Length
            sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        }
    }
    return $items
}

function Compare-BreadManifestContent {
    param($Before, $After)
    $b = @($Before | Sort-Object relativePath)
    $a = @($After | Sort-Object relativePath)
    if ($b.Count -ne $a.Count) { return $false }
    for ($i = 0; $i -lt $b.Count; $i++) {
        if ($b[$i].relativePath -ne $a[$i].relativePath) { return $false }
        if ([int64]$b[$i].length -ne [int64]$a[$i].length) { return $false }
        if ($b[$i].sha256 -ne $a[$i].sha256) { return $false }
    }
    return $true
}

function Save-BreadSession {
    param(
        [string]$SessionDir,
        $Session
    )
    $path = Join-Path $SessionDir 'session.json'
    $json = $Session | ConvertTo-Json -Depth 14
    Set-Content -LiteralPath $path -Value $json -Encoding UTF8
}

function Show-BreadHiddenWindow {
    param(
        [int]$ProcessId,
        [int]$WaitMilliseconds = 800
    )
    # Ask a tray-hidden Bread instance to show its window via the app's own
    # single-instance activation event (App.OnSecondInstanceActivation -> ShowFromTray).
    try {
        $ev = [System.Threading.EventWaitHandle]::OpenExisting('Local\Bread.SingleInstance.Activate')
        try { [void]$ev.Set() } finally { $ev.Dispose() }
    }
    catch {
        return $false
    }
    Start-Sleep -Milliseconds $WaitMilliseconds
    $visible = Get-BreadWindowInfo -ProcessId $ProcessId
    return ($null -ne $visible -and $visible.Visible)
}

function Move-BreadDirectory {
    param(
        [string]$Source,
        [string]$Destination
    )
    # Move-Item of a directory fails across volumes; fall back to copy-verify-remove so
    # archiving the old profile still works when session dir and profile are on different drives.
    $moveError = $null
    try {
        Move-Item -LiteralPath $Source -Destination $Destination -ErrorAction Stop
        return
    }
    catch {
        $moveError = $_.Exception.Message
    }
    if (Test-Path -LiteralPath $Destination) {
        throw "Cannot archive '$Source' to '$Destination': destination already exists. (Move error: $moveError)"
    }
    try {
        Copy-Item -LiteralPath $Source -Destination $Destination -Recurse -Force -ErrorAction Stop
    }
    catch {
        throw "Cannot archive '$Source' to '$Destination' (Move failed: $moveError; Copy failed: $($_.Exception.Message)). The source directory was left in place."
    }
    try {
        Remove-Item -LiteralPath $Source -Recurse -Force -ErrorAction Stop
    }
    catch {
        throw "Copied '$Source' to '$Destination' but could not remove the original source: $($_.Exception.Message). Both copies exist; remove the source after verifying the copy. (Move error: $moveError)"
    }
}

function Get-BreadScreenSummary {
    Add-Type -AssemblyName System.Windows.Forms -ErrorAction Stop
    $screens = @()
    foreach ($screen in [System.Windows.Forms.Screen]::AllScreens) {
        $screens += [pscustomobject]@{
            DeviceName = $screen.DeviceName
            Primary = $screen.Primary
            Bounds = [pscustomobject]@{ X = $screen.Bounds.X; Y = $screen.Bounds.Y; Width = $screen.Bounds.Width; Height = $screen.Bounds.Height }
            WorkingArea = [pscustomobject]@{ X = $screen.WorkingArea.X; Y = $screen.WorkingArea.Y; Width = $screen.WorkingArea.Width; Height = $screen.WorkingArea.Height }
        }
    }
    return $screens
}

function Send-BreadVirtualKey {
    param([int]$VirtualKey, [bool]$Down, [int]$DelayMilliseconds = 25)
    [BreadNative]::SendVirtualKey($VirtualKey, $Down)
    if ($DelayMilliseconds -gt 0) { Start-Sleep -Milliseconds $DelayMilliseconds }
}

function Get-BreadKeyVirtualKey {
    param([string]$Token)

    $map = @{
        'CTRL' = 0x11; 'CONTROL' = 0x11; 'SHIFT' = 0x10; 'ALT' = 0x12; 'WIN' = 0x5B; 'CMD' = 0x5B; 'SUPER' = 0x5B
        'ENTER' = 0x0D; 'RETURN' = 0x0D; 'TAB' = 0x09; 'ESC' = 0x1B; 'ESCAPE' = 0x1B
        'BACKSPACE' = 0x08; 'BKSP' = 0x08; 'SPACE' = 0x20; 'DELETE' = 0x2E; 'DEL' = 0x2E
        'INSERT' = 0x2D; 'INS' = 0x2D; 'HOME' = 0x24; 'END' = 0x23
        'PAGEUP' = 0x21; 'PGUP' = 0x21; 'PAGEDOWN' = 0x22; 'PGDN' = 0x22
        'UP' = 0x26; 'ARROWUP' = 0x26; 'DOWN' = 0x28; 'ARROWDOWN' = 0x28
        'LEFT' = 0x25; 'ARROWLEFT' = 0x25; 'RIGHT' = 0x27; 'ARROWRIGHT' = 0x27
        'PRINTSCREEN' = 0x2C; 'PAUSE' = 0x13; 'CAPSLOCK' = 0x14; 'NUMLOCK' = 0x90; 'SCROLLLOCK' = 0x91
        'PLUS' = 0xBB; 'MINUS' = 0xBD; 'COMMA' = 0xBC; 'PERIOD' = 0xBE; 'SLASH' = 0xBF
        'SEMICOLON' = 0xBA; 'QUOTE' = 0xDE; 'LBRACKET' = 0xDB; 'RBRACKET' = 0xDD; 'BACKSLASH' = 0xDC; 'BACKTICK' = 0xC0
    }
    $upper = $Token.ToUpperInvariant()
    if ($map.ContainsKey($upper)) { return [int]$map[$upper] }
    if ($upper -match '^F([1-9]|1[0-9]|2[0-4])$') {
        return [int](0x6F + [int]$Matches[1]) # F1=0x70
    }
    if ($upper -match '^NUMPAD([0-9])$') {
        return [int](0x60 + [int]$Matches[1])
    }
    if ($upper.Length -eq 1) {
        $ch = [int][char]$upper[0]
        if (($ch -ge 0x41 -and $ch -le 0x5A) -or ($ch -ge 0x30 -and $ch -le 0x39)) { return $ch }
        switch ($upper) {
            '-' { return 0xBD }
            '=' { return 0xBB }
            ',' { return 0xBC }
            '.' { return 0xBE }
            '/' { return 0xBF }
            ';' { return 0xBA }
            "'" { return 0xDE }
            '[' { return 0xDB }
            ']' { return 0xDD }
            '\' { return 0xDC }
            '`' { return 0xC0 }
        }
    }
    throw "Unsupported key token '$Token'. Use e.g. CTRL+S, ENTER, TAB, ESC, F5, UP, or pass literal text with -Text."
}

function Send-BreadKeySequence {
    param(
        [string]$Keys,
        [int]$DelayMilliseconds = 80
    )

    $tokens = @($Keys -split '\s+' | Where-Object { $_ -ne '' })
    foreach ($token in $tokens) {
        $parts = @($token -split '\+')
        $virtualKeys = @()
        foreach ($part in $parts) {
            if ($part -eq '') { throw "Invalid key token '$token'." }
            $virtualKeys += Get-BreadKeyVirtualKey -Token $part
        }
        $modifiers = @()
        if ($virtualKeys.Count -gt 1) {
            for ($i = 0; $i -lt $virtualKeys.Count - 1; $i++) {
                $vk = $virtualKeys[$i]
                if ($vk -notin @(0x11, 0x10, 0x12, 0x5B)) { throw "Only CTRL, SHIFT, ALT and WIN may be used as modifiers in '$token'." }
                $modifiers += $vk
            }
        }
        foreach ($vk in $modifiers) { Send-BreadVirtualKey -VirtualKey $vk -Down $true -DelayMilliseconds 25 }
        $main = $virtualKeys[$virtualKeys.Count - 1]
        Send-BreadVirtualKey -VirtualKey $main -Down $true -DelayMilliseconds 25
        Send-BreadVirtualKey -VirtualKey $main -Down $false -DelayMilliseconds 25
        [array]::Reverse($modifiers)
        foreach ($vk in $modifiers) { Send-BreadVirtualKey -VirtualKey $vk -Down $false -DelayMilliseconds 25 }
        if ($DelayMilliseconds -gt 0) { Start-Sleep -Milliseconds $DelayMilliseconds }
    }
}

function Send-BreadLiteralText {
    param([string]$Text, [int]$DelayMilliseconds = 5)
    foreach ($ch in $Text.ToCharArray()) {
        if ($ch -eq "`r") { continue }
        if ($ch -eq "`n") {
            Send-BreadVirtualKey -VirtualKey 0x0D -Down $true -DelayMilliseconds 20
            Send-BreadVirtualKey -VirtualKey 0x0D -Down $false -DelayMilliseconds 20
            continue
        }
        if ($ch -eq "`t") {
            Send-BreadVirtualKey -VirtualKey 0x09 -Down $true -DelayMilliseconds 20
            Send-BreadVirtualKey -VirtualKey 0x09 -Down $false -DelayMilliseconds 20
            continue
        }
        [BreadNative]::SendUnicodeChar($ch)
        if ($DelayMilliseconds -gt 0) { Start-Sleep -Milliseconds $DelayMilliseconds }
    }
}
