# Find a control in the main BreadBox window via UI Automation and inspect or act on it.
# Selector parameters (at least one required): -Name, -NameContains, -AutomationId,
# -ControlType, -ClassName. If more than one control matches, pass -Index (0-based).
[CmdletBinding()]
param(
    [string]$SessionDir,
    [int]$ProcessId = 0,
    [Parameter(Mandatory = $true)]
    [ValidateSet('get', 'invoke', 'click', 'toggle', 'select', 'expand', 'collapse', 'setvalue', 'focus', 'scroll-into-view')]
    [string]$Action,
    [string]$Name,
    [string]$NameContains,
    [string]$AutomationId,
    [string]$ControlType,
    [string]$ClassName,
    [int]$Index = -1,
    [string]$Value,
    [ValidateSet('left', 'right', 'middle')]
    [string]$Button = 'left',
    [int]$ClickCount = 1,
    [int]$WaitSeconds = 0,
    [switch]$MatchCase,
    [switch]$ScrollIntoView,
    [int]$HoldMilliseconds = 60
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\breadbox-common.ps1"
Initialize-BreadDpiAwareness
Initialize-BreadUIAutomation

if (-not $Name -and -not $NameContains -and -not $AutomationId -and -not $ControlType -and -not $ClassName) {
    throw 'Provide at least one selector: -Name, -NameContains, -AutomationId, -ControlType or -ClassName. Run get-ui-tree.ps1 first to see available controls.'
}
if ($Action -eq 'setvalue' -and -not $PSBoundParameters.ContainsKey('Value')) {
    throw '-Action setvalue requires -Value.'
}
if ($ClickCount -lt 1 -or $ClickCount -gt 3) { throw '-ClickCount must be 1, 2 or 3.' }

$ctx = Resolve-BreadContext -SessionDir $SessionDir -ProcessId $ProcessId
$ProcessId = $ctx.ProcessId
$window = Get-BreadWindowInfo -ProcessId $ProcessId
if ($null -eq $window) { throw "No visible Bread window found for process $ProcessId." }

$rootElement = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$window.Handle)
if ($null -eq $rootElement) { throw "Could not get a UI Automation element for window $($window.HandleHex)." }

$comparison = if ($MatchCase) { [StringComparison]::Ordinal } else { [StringComparison]::OrdinalIgnoreCase }
$normalizedControlType = $null
if ($ControlType) { $normalizedControlType = ($ControlType -replace '^\s*ControlType\.', '').Trim() }

function Find-BreadMatches {
    param([System.Windows.Automation.AutomationElement]$Root)
    $found = New-Object System.Collections.Generic.List[object]
    $all = $null
    try {
        $all = $Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.Condition]::TrueCondition)
    }
    catch {
        return $found
    }
    foreach ($el in $all) {
        $current = $null
        try { $current = $el.Current } catch { $current = $null }
        if ($null -eq $current) { continue }

        $ct = ($current.ControlType.ProgrammaticName -replace '^ControlType\.', '')
        $elName = [string]$current.Name
        $elAutoId = [string]$current.AutomationId
        $elClass = [string]$current.ClassName

        if ($Name -and [string]::Compare($elName, $Name, $comparison) -ne 0) { continue }
        if ($NameContains -and $elName.IndexOf($NameContains, $comparison) -lt 0) { continue }
        if ($AutomationId -and [string]::Compare($elAutoId, $AutomationId, $comparison) -ne 0) { continue }
        if ($normalizedControlType -and [string]::Compare($ct, $normalizedControlType, [StringComparison]::OrdinalIgnoreCase) -ne 0) { continue }
        if ($ClassName -and [string]::Compare($elClass, $ClassName, $comparison) -ne 0) { continue }

        $rect = $null
        try {
            $r = $current.BoundingRectangle
            if (-not [double]::IsNaN($r.Width) -and -not [double]::IsInfinity($r.Width) -and
                -not [double]::IsNaN($r.Height) -and -not [double]::IsInfinity($r.Height)) {
                $rect = [pscustomobject]@{ X = $r.X; Y = $r.Y; Width = $r.Width; Height = $r.Height }
            }
        }
        catch { $rect = $null }

        $found.Add([pscustomobject]@{
            Element = $el
            ControlType = $ct
            Name = $elName
            AutomationId = $elAutoId
            ClassName = $elClass
            Rect = $rect
            Enabled = [bool]$current.IsEnabled
            Offscreen = [bool]$current.IsOffscreen
            Focusable = [bool]$current.IsKeyboardFocusable
        })
    }
    return $found
}

$waitDeadline = (Get-Date).AddSeconds($WaitSeconds)
$matches = @()
while ($true) {
    $matches = @(Find-BreadMatches -Root $rootElement)
    if ($matches.Count -gt 0) { break }
    if ((Get-Date) -ge $waitDeadline) { break }
    Start-Sleep -Milliseconds 250
}

$selectorText = @()
if ($Name) { $selectorText += "Name='$Name'" }
if ($NameContains) { $selectorText += "NameContains='$NameContains'" }
if ($AutomationId) { $selectorText += "AutomationId='$AutomationId'" }
if ($ControlType) { $selectorText += "ControlType='$ControlType'" }
if ($ClassName) { $selectorText += "ClassName='$ClassName'" }
$selectorText = $selectorText -join ', '

if ($matches.Count -eq 0) {
    throw "No control matched selector ($selectorText). Run get-ui-tree.ps1 to inspect the current tree, or increase -WaitSeconds if the UI may still be loading."
}

if ($matches.Count -gt 1 -and $Index -lt 0) {
    Write-Output "AMBIGUOUS=Selector matched $($matches.Count) elements. Re-run with -Index (0..$($matches.Count - 1)) or a more specific selector."
    for ($i = 0; $i -lt $matches.Count; $i++) {
        $m = $matches[$i]
        $rectText = if ($m.Rect) { "{0},{1},{2},{3}" -f $m.Rect.X, $m.Rect.Y, $m.Rect.Width, $m.Rect.Height } else { 'none' }
        Write-Output ("CANDIDATE[{0}] {1} name=""{2}"" id=""{3}"" class=""{4}"" rect={5} en={6} off={7}" -f $i, $m.ControlType, $m.Name, $m.AutomationId, $m.ClassName, $rectText, $m.Enabled, $m.Offscreen)
    }
    exit 2
}

if ($Index -lt 0) { $Index = 0 }
if ($Index -ge $matches.Count) {
    throw "Index $Index is out of range; selector matched $($matches.Count) element(s)."
}
$match = $matches[$Index]
$element = $match.Element

function Get-PatternNames {
    param($Element)
    $names = @()
    try {
        foreach ($p in $Element.GetSupportedPatterns()) {
            $names += ($p.ProgrammaticName -replace 'PatternIdentifiers\.Pattern$', '')
        }
    }
    catch { }
    return $names
}

function Write-MatchHeader {
    param($Match, [int]$MatchCount, [int]$SelectedIndex)
    $supported = @(Get-PatternNames -Element $Match.Element)
    $rect = $Match.Rect
    $rectText = if ($rect) { "{0},{1},{2},{3}" -f [math]::Round($rect.X, 1), [math]::Round($rect.Y, 1), [math]::Round($rect.Width, 1), [math]::Round($rect.Height, 1) } else { 'none' }
    Write-Output "MATCH_COUNT=$MatchCount"
    Write-Output "SELECTED_INDEX=$SelectedIndex"
    Write-Output "CONTROL_TYPE=$($Match.ControlType)"
    Write-Output "NAME=$($Match.Name)"
    Write-Output "AUTOMATION_ID=$($Match.AutomationId)"
    Write-Output "CLASS_NAME=$($Match.ClassName)"
    Write-Output "RECT=$rectText"
    Write-Output "ENABLED=$($Match.Enabled)"
    Write-Output "OFFSCREEN=$($Match.Offscreen)"
    Write-Output "FOCUSABLE=$($Match.Focusable)"
    Write-Output "PATTERNS=$($supported -join ',')"
}

$supportedPatterns = @(Get-PatternNames -Element $element)
$supports = { param($patternName) $supportedPatterns -contains $patternName }

if ($Action -eq 'get') {
    Write-Output 'ACTION=get'
    Write-MatchHeader -Match $match -MatchCount $matches.Count -SelectedIndex $Index
    try { Write-Output "HAS_KEYBOARD_FOCUS=$($element.Current.HasKeyboardFocus)" } catch { }
    try {
        $help = [string]$element.Current.HelpText
        if ($help) { Write-Output "HELP_TEXT=$help" }
    }
    catch { }
    if (& $supports 'Toggle') {
        try {
            $p = $element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
            Write-Output "TOGGLE_STATE=$($p.Current.ToggleState)"
        }
        catch { }
    }
    if (& $supports 'SelectionItem') {
        try {
            $p = $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
            Write-Output "SELECTED=$($p.Current.IsSelected)"
        }
        catch { }
    }
    if (& $supports 'ExpandCollapse') {
        try {
            $p = $element.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
            Write-Output "EXPAND_COLLAPSE_STATE=$($p.Current.ExpandCollapseState)"
        }
        catch { }
    }
    if (& $supports 'Value') {
        try {
            $p = $element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            if ($p.Current.IsReadOnly) { Write-Output 'VALUE_READONLY=True' }
            if ($element.Current.IsPassword) { Write-Output 'VALUE=<password>' }
            else { Write-Output "VALUE=$($p.Current.Value)" }
        }
        catch { }
    }
    if (& $supports 'RangeValue') {
        try {
            $p = $element.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
            Write-Output "RANGE_VALUE=$($p.Current.Value) MIN=$($p.Current.Minimum) MAX=$($p.Current.Maximum)"
        }
        catch { }
    }
    exit 0
}

# All other actions need an enabled, live element (scroll-into-view/focus are allowed).
if (-not $match.Enabled -and $Action -notin @('focus', 'scroll-into-view')) {
    throw "Element '$($match.Name)' ($($match.ControlType)) is disabled; action '$Action' was not attempted."
}

if ($Action -eq 'click' -and $window.Minimized) {
    throw 'Bread window is minimized. Restore it first with set-window.ps1 -State Normal.'
}

$stateAfter = $null
$extraLines = @()

try {
switch ($Action) {
    'focus' {
        $element.SetFocus()
        Start-Sleep -Milliseconds 120
        $extraLines += "HAS_KEYBOARD_FOCUS=$($element.Current.HasKeyboardFocus)"
    }
    'scroll-into-view' {
        if (-not (& $supports 'ScrollItem')) { throw "Element '$($match.Name)' does not support ScrollItemPattern." }
        $p = $element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern)
        $p.ScrollIntoView()
        Start-Sleep -Milliseconds 250
    }
    'invoke' {
        if (-not (& $supports 'Invoke')) { throw "Element '$($match.Name)' does not support InvokePattern. Supported patterns: $($supportedPatterns -join ', '). Try -Action click." }
        $p = $element.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
        $p.Invoke()
        Start-Sleep -Milliseconds 300
    }
    'toggle' {
        if (-not (& $supports 'Toggle')) { throw "Element '$($match.Name)' does not support TogglePattern." }
        $p = $element.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
        $p.Toggle()
        Start-Sleep -Milliseconds 200
        $stateAfter = "TOGGLE_STATE=$($p.Current.ToggleState)"
    }
    'select' {
        if (-not (& $supports 'SelectionItem')) { throw "Element '$($match.Name)' does not support SelectionItemPattern." }
        $p = $element.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $p.Select()
        Start-Sleep -Milliseconds 250
        $stateAfter = "SELECTED=$($p.Current.IsSelected)"
    }
    'expand' {
        if (-not (& $supports 'ExpandCollapse')) { throw "Element '$($match.Name)' does not support ExpandCollapsePattern." }
        $p = $element.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        $p.Expand()
        Start-Sleep -Milliseconds 250
        $stateAfter = "EXPAND_COLLAPSE_STATE=$($p.Current.ExpandCollapseState)"
    }
    'collapse' {
        if (-not (& $supports 'ExpandCollapse')) { throw "Element '$($match.Name)' does not support ExpandCollapsePattern." }
        $p = $element.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        $p.Collapse()
        Start-Sleep -Milliseconds 250
        $stateAfter = "EXPAND_COLLAPSE_STATE=$($p.Current.ExpandCollapseState)"
    }
    'setvalue' {
        if (& $supports 'Value') {
            $p = $element.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern)
            if ($p.Current.IsReadOnly) { throw "Element '$($match.Name)' is read-only." }
            $p.SetValue($Value)
            Start-Sleep -Milliseconds 150
            $stateAfter = if ($element.Current.IsPassword) { 'VALUE=<password>' } else { "VALUE=$($p.Current.Value)" }
        }
        elseif (& $supports 'RangeValue') {
            $p = $element.GetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern)
            if ($p.Current.IsReadOnly) { throw "Element '$($match.Name)' is read-only." }
            $parsed = [double]::Parse($Value, [Globalization.CultureInfo]::InvariantCulture)
            $p.SetValue($parsed)
            Start-Sleep -Milliseconds 150
            $stateAfter = "RANGE_VALUE=$($p.Current.Value)"
        }
        else {
            throw "Element '$($match.Name)' supports neither ValuePattern nor RangeValuePattern. Supported patterns: $($supportedPatterns -join ', '). For text entry, try -Action focus followed by send-keys.ps1 -Text."
        }
    }
    'click' {
        if ($ScrollIntoView -and (& $supports 'ScrollItem')) {
            try { $element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView(); Start-Sleep -Milliseconds 200 } catch { }
        }
        $currentRect = $null
        try { $currentRect = $element.Current.BoundingRectangle } catch { $currentRect = $null }
        if ($null -eq $currentRect -or [double]::IsNaN($currentRect.Width) -or $currentRect.Width -le 0 -or $currentRect.Height -le 0) {
            throw "Element '$($match.Name)' has no clickable bounding rectangle; it may be collapsed or offscreen."
        }
        if ($element.Current.IsOffscreen) {
            throw "Element '$($match.Name)' is offscreen. Try -ScrollIntoView or navigate to its page first."
        }
        $fg = [BreadNative]::ForceForeground([IntPtr]$window.Handle)
        if (-not $fg) { Write-Output 'WARNING=Could not confirm the Bread window became foreground before clicking.' }
        Start-Sleep -Milliseconds 180

        $point = $null
        try {
            $cp = $element.GetClickablePoint()
            if (-not [double]::IsNaN($cp.X) -and -not [double]::IsNaN($cp.Y)) { $point = $cp }
        }
        catch { $point = $null }
        if ($null -eq $point) {
            $point = [pscustomobject]@{ X = ($currentRect.X + $currentRect.Width / 2.0); Y = ($currentRect.Y + $currentRect.Height / 2.0) }
        }
        $clickX = [int][math]::Round($point.X)
        $clickY = [int][math]::Round($point.Y)
        [void][BreadNative]::SetCursorPos($clickX, $clickY)
        Start-Sleep -Milliseconds 90

        $downFlag = switch ($Button) { 'left' { 0x0002 } 'right' { 0x0008 } 'middle' { 0x0020 } }
        $upFlag = switch ($Button) { 'left' { 0x0004 } 'right' { 0x0010 } 'middle' { 0x0040 } }
        for ($click = 0; $click -lt $ClickCount; $click++) {
            [BreadNative]::mouse_event([uint32]$downFlag, 0, 0, 0, [UIntPtr]::Zero)
            Start-Sleep -Milliseconds $HoldMilliseconds
            [BreadNative]::mouse_event([uint32]$upFlag, 0, 0, 0, [UIntPtr]::Zero)
            if ($click -lt ($ClickCount - 1)) { Start-Sleep -Milliseconds 90 }
        }
        Start-Sleep -Milliseconds 250
        $extraLines += "CLICK_X=$clickX"
        $extraLines += "CLICK_Y=$clickY"
        $extraLines += "BUTTON=$Button"
        $extraLines += "CLICK_COUNT=$ClickCount"
    }
}
}
catch {
    throw "Action '$Action' failed for element '$($match.Name)' ($($match.ControlType)): $($_.Exception.Message)"
}

Write-Output "ACTION=$Action"
Write-MatchHeader -Match $match -MatchCount $matches.Count -SelectedIndex $Index
foreach ($line in $extraLines) { Write-Output $line }
if ($stateAfter) { Write-Output $stateAfter }
if ($Action -notin @('click', 'focus', 'scroll-into-view')) {
    try {
        $still = $element.Current
        Write-Output "ENABLED_AFTER=$($still.IsEnabled) OFFSCREEN_AFTER=$($still.IsOffscreen)"
    }
    catch { Write-Output 'ELEMENT_AFTER=unavailable (element may have been replaced by navigation)' }
}
exit 0
