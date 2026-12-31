# Read the UI Automation control tree of the main BreadBox window.
# Prints one line per control (depth, type, name, AutomationId, rectangle, state, patterns)
# and optionally saves the full tree as JSON.
[CmdletBinding()]
param(
    [string]$SessionDir,
    [int]$ProcessId = 0,
    [int]$MaxDepth = 8,
    [int]$MaxElements = 300,
    [string[]]$ControlType,
    [string]$NameContains,
    [string]$AutomationId,
    [string]$OutFile,
    [switch]$SkipPatterns,
    [switch]$Json
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\breadbox-common.ps1"
Initialize-BreadDpiAwareness
Initialize-BreadUIAutomation

$ctx = Resolve-BreadContext -SessionDir $SessionDir -ProcessId $ProcessId
$ProcessId = $ctx.ProcessId
$window = Get-BreadWindowInfo -ProcessId $ProcessId
if ($null -eq $window) {
    throw "No visible Bread window found for process $ProcessId."
}
$rootElement = [System.Windows.Automation.AutomationElement]::FromHandle([IntPtr]$window.Handle)
if ($null -eq $rootElement) { throw "Could not get a UI Automation element for window $($window.HandleHex)." }

$typeFilter = @()
if ($ControlType) {
    $typeFilter = @($ControlType | ForEach-Object { ($_ -replace '^\s*ControlType\.', '').Trim().ToLowerInvariant() } | Where-Object { $_ -ne '' })
}

$script:TreeItems = New-Object System.Collections.Generic.List[object]
$script:VisitedCount = 0
$script:Truncated = $false
$walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker

function Visit-BreadUiNode {
    param(
        [System.Windows.Automation.AutomationElement]$Element,
        [int]$Depth
    )

    if ($script:VisitedCount -ge 6000 -or $script:TreeItems.Count -ge $MaxElements) {
        $script:Truncated = $true
        return
    }
    $script:VisitedCount++

    $current = $null
    try { $current = $Element.Current } catch { $current = $null }

    if ($null -ne $current) {
        $ct = ($current.ControlType.ProgrammaticName -replace '^ControlType\.', '')
        $name = [string]$current.Name
        $autoId = [string]$current.AutomationId
        $className = [string]$current.ClassName
        $enabled = [bool]$current.IsEnabled
        $offscreen = [bool]$current.IsOffscreen
        $focusable = [bool]$current.IsKeyboardFocusable

        $include = $true
        if ($typeFilter.Count -gt 0 -and ($typeFilter -notcontains $ct.ToLowerInvariant())) { $include = $false }
        if ($include -and $NameContains -and $name.IndexOf($NameContains, [StringComparison]::OrdinalIgnoreCase) -lt 0) { $include = $false }
        if ($include -and $AutomationId -and ($autoId -ine $AutomationId)) { $include = $false }

        if ($include) {
            $rectObj = $null
            try {
                $r = $current.BoundingRectangle
                if (-not [double]::IsNaN($r.Width) -and -not [double]::IsInfinity($r.Width) -and
                    -not [double]::IsNaN($r.Height) -and -not [double]::IsInfinity($r.Height) -and
                    $r.Width -gt 0 -and $r.Height -gt 0) {
                    $rectObj = [ordered]@{
                        x = [math]::Round($r.X, 1)
                        y = [math]::Round($r.Y, 1)
                        width = [math]::Round($r.Width, 1)
                        height = [math]::Round($r.Height, 1)
                    }
                }
            }
            catch { $rectObj = $null }

            $patterns = @()
            if (-not $SkipPatterns) {
                try {
                    foreach ($p in $Element.GetSupportedPatterns()) {
                        $patterns += ($p.ProgrammaticName -replace 'PatternIdentifiers\.Pattern$', '')
                    }
                }
                catch { }
            }

            $script:TreeItems.Add([pscustomobject]@{
                depth = $Depth
                controlType = $ct
                name = $name
                automationId = $autoId
                className = $className
                rect = $rectObj
                enabled = $enabled
                offscreen = $offscreen
                focusable = $focusable
                patterns = $patterns
            })
        }
    }

    if ($Depth -ge $MaxDepth) {
        $probe = $null
        try { $probe = $walker.GetFirstChild($Element) } catch { $probe = $null }
        if ($null -ne $probe) { $script:Truncated = $true }
        return
    }
    if ($script:VisitedCount -ge 6000 -or $script:TreeItems.Count -ge $MaxElements) {
        $script:Truncated = $true
        return
    }

    $child = $null
    try { $child = $walker.GetFirstChild($Element) } catch { $child = $null }
    while ($null -ne $child) {
        Visit-BreadUiNode -Element $child -Depth ($Depth + 1)
        if ($script:VisitedCount -ge 6000 -or $script:TreeItems.Count -ge $MaxElements) {
            $script:Truncated = $true
            return
        }
        $next = $null
        try { $next = $walker.GetNextSibling($child) } catch { $next = $null }
        $child = $next
    }
}

Visit-BreadUiNode -Element $rootElement -Depth 0

$resolvedSessionDir = $ctx.SessionDir
if (-not $OutFile -and $resolvedSessionDir) {
    $OutFile = Join-Path $resolvedSessionDir ("ui-tree-{0}.json" -f (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
}
$payload = [ordered]@{
    generatedUtc = (Get-Date).ToUniversalTime().ToString('o')
    processId = $ProcessId
    window = [ordered]@{
        handle = $window.HandleHex
        title = $window.Title
        className = $window.ClassName
        x = $window.X
        y = $window.Y
        width = $window.Width
        height = $window.Height
        dpi = $window.Dpi
        scalePercent = $window.ScalePercent
        minimized = $window.Minimized
    }
    filters = [ordered]@{
        maxDepth = $MaxDepth
        maxElements = $MaxElements
        controlType = @($typeFilter)
        nameContains = $NameContains
        automationId = $AutomationId
    }
    visitedElements = $script:VisitedCount
    matchedElements = $script:TreeItems.Count
    truncated = $script:Truncated
    items = $script:TreeItems.ToArray()
}

if ($OutFile) {
    $OutFile = [IO.Path]::GetFullPath($OutFile)
    $parent = Split-Path -Parent $OutFile
    if ($parent -and -not (Test-Path -LiteralPath $parent)) { [void](New-Item -ItemType Directory -Path $parent -Force) }
    Set-Content -LiteralPath $OutFile -Value (ConvertTo-Json -InputObject $payload -Depth 10) -Encoding UTF8
}

if ($Json) {
    Write-Output (ConvertTo-Json -InputObject $payload -Depth 10)
    exit 0
}

Write-Output "WINDOW_HANDLE=$($window.HandleHex)"
Write-Output "WINDOW_TITLE=$($window.Title)"
Write-Output "WINDOW_RECT=$($window.X),$($window.Y),$($window.Width),$($window.Height)"
Write-Output "WINDOW_DPI=$($window.Dpi) (scale $($window.ScalePercent)%)"
Write-Output "VISITED=$($script:VisitedCount) MATCHED=$($script:TreeItems.Count) TRUNCATED=$($script:Truncated)"
if ($OutFile) { Write-Output "UI_TREE_JSON=$OutFile" }
foreach ($item in $script:TreeItems) {
    $indent = '  ' * [int]$item.depth
    $displayName = ([string]$item.name -replace "[`r`n]", ' ')
    if ($displayName.Length -gt 140) { $displayName = $displayName.Substring(0, 137) + '...' }
    $displayName = $displayName -replace '"', "'"
    $rectText = if ($item.rect) { "$($item.rect.x),$($item.rect.y),$($item.rect.width),$($item.rect.height)" } else { 'none' }
    $idText = if ($item.automationId) { " id=""$($item.automationId)""" } else { '' }
    $patternText = if ($item.patterns.Count -gt 0) { ' pat=' + ($item.patterns -join ',') } else { '' }
    $line = "{0}[{1}] {2} name=""{3}""{4} rect={5} en={6} off={7} foc={8}{9}" -f $indent, $item.depth, $item.controlType, $displayName, $idText, $rectText, $item.enabled, $item.offscreen, $item.focusable, $patternText
    Write-Output $line
}
if ($script:Truncated) { Write-Output 'NOTE=Tree output was truncated (MaxDepth, MaxElements or the visited-element cap); narrow the filters or raise the limits for deeper inspection.' }
exit 0
