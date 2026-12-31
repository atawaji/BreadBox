# Build (and optionally test) the BreadBox solution and report the Desktop executable.
[CmdletBinding()]
param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [switch]$RunTests,
    [string]$LogPath
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..\..\..')).Path
$sln = Join-Path $repoRoot 'Bread.sln'
if (-not (Test-Path -LiteralPath $sln)) {
    throw "Solution not found at '$sln'. Run this script from a BreadBox repository checkout."
}
if (-not $LogPath) {
    $logDir = 'C:\Temp\opencode\bread-qa'
    if (-not (Test-Path -LiteralPath $logDir)) { [void](New-Item -ItemType Directory -Path $logDir -Force) }
    $LogPath = Join-Path $logDir ("build-{0}-{1}.log" -f $Configuration, (Get-Date -Format 'yyyyMMdd-HHmmss'))
}
$log = New-Object System.Collections.Generic.List[string]
function Write-LogLine {
    param([string]$Line)
    $log.Add($Line)
    Write-Output $Line
}

Write-LogLine ("REPO={0}" -f $repoRoot)
Write-LogLine ("SOLUTION={0}" -f $sln)
Write-LogLine ("CONFIGURATION={0}" -f $Configuration)
Write-LogLine ("DOTNET_VERSION={0}" -f (& dotnet --version 2>&1))
Write-LogLine '--- dotnet build ---'

$buildOutput = @(& dotnet build $sln -c $Configuration --nologo -v minimal 2>&1 | ForEach-Object { "$_" })
$buildExit = $LASTEXITCODE
foreach ($line in $buildOutput) { Write-LogLine $line }
Write-LogLine ("BUILD_EXIT_CODE={0}" -f $buildExit)

$testExit = $null
if ($RunTests) {
    Write-LogLine '--- dotnet test --no-build ---'
    if ($buildExit -ne 0) {
        Write-LogLine 'TESTS_SKIPPED=build failed'
        $testExit = 1
    }
    else {
        $testOutput = @(& dotnet test $sln -c $Configuration --no-build --nologo 2>&1 | ForEach-Object { "$_" })
        $testExit = $LASTEXITCODE
        foreach ($line in $testOutput) { Write-LogLine $line }
        Write-LogLine ("TEST_EXIT_CODE={0}" -f $testExit)
    }
}

# Locate the built Desktop executable (same logic as the desktop-control skill).
$candidates = @()
$bin = Join-Path $repoRoot 'src\Bread.Desktop\bin'
foreach ($root in @(
        (Join-Path $bin $Configuration),
        (Join-Path $bin (Join-Path 'x64' $Configuration)),
        (Join-Path $bin (Join-Path 'ARM64' $Configuration)),
        (Join-Path $bin (Join-Path 'x86' $Configuration)))) {
    if (Test-Path -LiteralPath $root) {
        $candidates += @(Get-ChildItem -LiteralPath $root -Recurse -Filter 'Bread.exe' -File -ErrorAction SilentlyContinue)
    }
}
$exe = $candidates | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
if ($null -eq $exe) {
    Write-LogLine 'EXE_FOUND=False'
}
else {
    Write-LogLine ("EXE_PATH={0}" -f $exe.FullName)
    Write-LogLine ("EXE_LENGTH={0}" -f $exe.Length)
    Write-LogLine ("EXE_LAST_WRITE_UTC={0}" -f $exe.LastWriteTimeUtc.ToString('o'))
    Write-LogLine ("EXE_SHA256={0}" -f (Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash)
}

$log.Add(("LOG={0}" -f $LogPath))
Set-Content -LiteralPath $LogPath -Value ($log -join [Environment]::NewLine) -Encoding UTF8
Write-Output ("LOG={0}" -f $LogPath)

if ($buildExit -ne 0) { exit $buildExit }
if ($null -ne $testExit -and $testExit -ne 0) { exit $testExit }
exit 0
