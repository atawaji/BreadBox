param(
    [string]$version,
    [string]$incVersion
)

# Call this script with "powershell -ExecutionPolicy Bypass -File .\tools\build.ps1" (works from any folder)
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
$repoRoot  = Split-Path -Parent $scriptDir
$outputDir = Join-Path $repoRoot "publish"
$solutionPath = Join-Path $repoRoot "BreadBox.Aim.sln"
$csprojPath = Join-Path $repoRoot "src\Bread.Aim.App\Bread.Aim.App.csproj"

# ---------------------------------------------------------------------------------------------
# Code signing
# ---------------------------------------------------------------------------------------------
# Unsigned binaries are the main reason releases get flagged: Defender's cloud ML and Chrome's
# Safe Browsing both score an unknown, unsigned .exe as "no reputation". A signature moves the
# reputation onto the CERTIFICATE, which carries across builds.
#
# Configured entirely through environment variables, so no secret ever lives in this file:
#
#   SIGN_CERT_THUMBPRINT  Thumbprint of a certificate in CurrentUser\My or LocalMachine\My. The
#                         usual setup for an OV certificate on a hardware token.
#   SIGN_CERT_PFX         Path to a .pfx file, used with SIGN_CERT_PASSWORD. Alternative to the store.
#   SIGN_CERT_PASSWORD    Password for that .pfx.
#   SIGN_COMMAND          Escape hatch for cloud signing services (Azure Trusted Signing, DigiCert
#                         KeyLocker, SSL.com eSigner, or plain signtool.exe): a command line in which
#                         {file} is replaced by each file to sign. Takes precedence over the above.
#   SIGN_TIMESTAMP_URL    Timestamp server, default http://timestamp.digicert.com. Without a
#                         timestamp every signature expires with the certificate.
#   SIGN_REQUIRED         1/true/yes: a build that cannot sign FAILS instead of quietly shipping
#                         unsigned binaries. Set this in CI for releases.
#
# With nothing configured the build still runs and only warns - local development needs no cert.

function Get-SigningCertificate {
    if ($env:SIGN_CERT_THUMBPRINT) {
        $thumb = ($env:SIGN_CERT_THUMBPRINT -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
        foreach ($store in @('Cert:\CurrentUser\My', 'Cert:\LocalMachine\My')) {
            $found = @(Get-ChildItem $store -ErrorAction SilentlyContinue | Where-Object { $_.Thumbprint -eq $thumb })
            if ($found.Count -gt 0) { return $found[0] }
        }
        throw "SIGN_CERT_THUMBPRINT is set, but no certificate with thumbprint $thumb exists in CurrentUser\My or LocalMachine\My."
    }

    if ($env:SIGN_CERT_PFX) {
        if (-not (Test-Path $env:SIGN_CERT_PFX)) {
            throw "SIGN_CERT_PFX points to '$($env:SIGN_CERT_PFX)', which does not exist."
        }
        # An empty SecureString rather than $null: passing $null makes the X509Certificate2
        # constructor overload ambiguous on Windows PowerShell 5.1.
        $secure = if ($env:SIGN_CERT_PASSWORD) {
            ConvertTo-SecureString $env:SIGN_CERT_PASSWORD -AsPlainText -Force
        } else {
            New-Object System.Security.SecureString
        }
        return New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($env:SIGN_CERT_PFX, $secure)
    }

    return $null
}

function Invoke-CodeSigning {
    param([string]$publishDir)

    $required = $env:SIGN_REQUIRED -match '^(1|true|yes)$'
    $timestamp = if ($env:SIGN_TIMESTAMP_URL) { $env:SIGN_TIMESTAMP_URL } else { 'http://timestamp.digicert.com' }

    $cert = $null
    if (-not $env:SIGN_COMMAND) {
        $cert = Get-SigningCertificate
        if (-not $cert) {
            $msg = "No code signing certificate configured (SIGN_CERT_THUMBPRINT / SIGN_CERT_PFX / SIGN_COMMAND) - the output stays UNSIGNED."
            if ($required) { throw "$msg SIGN_REQUIRED is set, so this build fails." }
            Write-Warning $msg
            return
        }
    }

    # Only the executables this build produced at the top of $publishDir; already-valid signatures
    # are left alone.
    $targets = @(Get-ChildItem -Path $publishDir -Filter *.exe -File |
                 Where-Object { (Get-AuthenticodeSignature $_.FullName).Status -ne 'Valid' })
    if ($targets.Count -eq 0) {
        Write-Host "Code signing: nothing to sign in $publishDir."
        return
    }

    Write-Host ""
    Write-Host "Signing $($targets.Count) executable(s) in $publishDir ..."
    $failures = @()
    foreach ($file in $targets) {
        try {
            if ($env:SIGN_COMMAND) {
                # Plain string replace, not -replace: a regex would mangle backslashes in the path.
                $command = $env:SIGN_COMMAND.Replace('{file}', $file.FullName)
                Invoke-Expression $command
                if ($LASTEXITCODE -ne 0) { throw "SIGN_COMMAND exited with code $LASTEXITCODE" }
            } else {
                $null = Set-AuthenticodeSignature -FilePath $file.FullName -Certificate $cert `
                    -HashAlgorithm SHA256 -TimestampServer $timestamp -ErrorAction Stop
            }

            # Verify rather than trust: a silent failure here would ship an unsigned binary.
            $sig = Get-AuthenticodeSignature $file.FullName
            if ($sig.Status -ne 'Valid') {
                throw "signature check says '$($sig.Status)' ($($sig.StatusMessage))"
            }
            Write-Host "  signed: $($file.Name)  [$($sig.SignerCertificate.Subject)]"
        } catch {
            $failures += "$($file.Name): $_"
            Write-Warning "  FAILED: $($file.Name): $_"
        }
    }

    if ($failures.Count -gt 0 -and $required) {
        throw "Code signing failed for $($failures.Count) file(s):`n" + ($failures -join "`n")
    }
}

# Publishes the app once with or without CUDA. Each variant goes to its own folder so the CUDA
# build's native onnxruntime.dll can never leak into the DirectML build.
function Build-ProjectWithCuda {
    param(
        [bool]$isCuda,
        [string]$publishDir
    )

    $isCudaValue = if ($isCuda) { "true" } else { "false" }

    $commonArgs = @(
        '-c', 'Release',
        '-r', 'win-x64',
        '-p:PublishSingleFile=true',
        '-p:SelfContained=true',
        '-p:DebugType=None',
        "-p:IsCuda=$isCudaValue",
        '-o', $publishDir
    )

    dotnet clean $solutionPath --configuration Release

    # Fresh, empty per-variant output folder every run.
    if (Test-Path $publishDir) {
        Remove-Item -Recurse -Force $publishDir
        Write-Host "Cleared previous output at $publishDir"
    }

    Write-Host ""
    Write-Host "Publishing BreadBox Aim (IsCuda=$isCudaValue) -> $publishDir ..."
    dotnet publish $csprojPath @commonArgs
    if ($LASTEXITCODE -ne 0) { throw "BreadBox Aim publish failed with exit code $LASTEXITCODE" }
    # Without its own onnxruntime.dll next to the exe the app may load an old one from System32.
    if (-not (Test-Path (Join-Path $publishDir "onnxruntime.dll"))) { throw "onnxruntime.dll is missing in $publishDir" }

    Invoke-CodeSigning -publishDir $publishDir
}

# Check if the output directory exists and delete it
if (Test-Path $outputDir) {
    Remove-Item -Recurse -Force $outputDir
    Write-Host "Output directory $outputDir deleted."
} else {
    Write-Host "Output directory $outputDir does not exist, no need to delete."
}

# Clean the project
dotnet clean $solutionPath --configuration Release

# Get the version from the .csproj file
[xml]$csproj = Get-Content $csprojPath
$currentVersion = [string]($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)

function Increment-Version {
    param(
        [string]$version,
        [string]$component = "build"
    )

    $versionParts = $version.Split('.')

    switch ($component) {
        "major" {
            $versionParts[0] = [int]$versionParts[0] + 1
            $versionParts[1] = 0
            $versionParts[2] = 0
            $versionParts[3] = 0
        }
        "minor" {
            $versionParts[1] = [int]$versionParts[1] + 1
            $versionParts[2] = 0
            $versionParts[3] = 0
        }
        "patch" {
            $versionParts[2] = [int]$versionParts[2] + 1
            $versionParts[3] = 0
        }
        default {
            $versionParts[3] = [int]$versionParts[3] + 1
        }
    }

    return "$($versionParts[0]).$($versionParts[1]).$($versionParts[2]).$($versionParts[3])"
}

function Replace-Version {
    param(
        [string]$oldVersion,
        [string]$newVersion,
        [string]$filePath
    )

    $csprojContent = Get-Content $filePath -Raw -Encoding UTF8
    $newCsprojContent = $csprojContent -replace "<Version>$([regex]::Escape($oldVersion))</Version>", "<Version>$newVersion</Version>"
    $newCsprojContent | Out-File -FilePath $filePath -Encoding utf8 -NoNewline
}

# Update the version if needed
$versionUpdated = $false
$currentVersion = $currentVersion -replace '(^\s+|\s+$)','' -replace '\s+',' '
$oldversion = $currentVersion
if ($version) {
    $currentVersion = $version
    $versionUpdated = $true
    Write-Host "Version updated to $currentVersion"
} elseif ($incVersion) {
    Write-Host "Incrementing version by $incVersion"
    $currentVersion = Increment-Version -version $currentVersion -component $incVersion
    $versionUpdated = $true
    Write-Host "Version incremented to $currentVersion"
}

if ($versionUpdated -and $currentVersion -ne $oldversion) {
    Write-Host "old version: $oldversion |"
    Write-Host "Saving the updated .csproj file."
    Write-Host "Current version: $currentVersion"

    Replace-Version -oldVersion $oldversion -newVersion $currentVersion -filePath $csprojPath
}

# Each variant lands in its own folder under publish/ so the two builds can never mix native DLLs.
$cudaDir = Join-Path $outputDir "cuda"
$dmlDir  = Join-Path $outputDir "directml"

$buildSucceeded = $true

# ---- CUDA variant ----
try {
    Write-Host "Building the CUDA variant -> $cudaDir ..."
    Build-ProjectWithCuda -isCuda:$true -publishDir $cudaDir
} catch {
    $buildSucceeded = $false
    Write-Host "CUDA build failed: $_"
    if ($versionUpdated) { Replace-Version -oldVersion $currentVersion -newVersion $oldversion -filePath $csprojPath }
}

if ($buildSucceeded) {
    # ZIP the CUDA build (Release_<v>_cuda.zip) from the cuda\ folder.
    $zipFileName = ("Release_${currentVersion}_cuda.zip" -replace '(^\s+|\s+$)','' -replace '\s+',' ')
    Compress-Archive -Path "$cudaDir\*" -DestinationPath (Join-Path $outputDir $zipFileName) -Force
    Write-Host "CUDA build compressed into $zipFileName."

    # ---- DirectML variant ----
    try {
        Write-Host "Building the DirectML variant -> $dmlDir ..."
        Build-ProjectWithCuda -isCuda:$false -publishDir $dmlDir
    } catch {
        $buildSucceeded = $false
        Write-Host "DirectML build failed: $_"
    }
}

if ($buildSucceeded) {
    # ZIP the DirectML build (plain Release_<v>.zip - the "normal" download) from the directml\ folder.
    $zipFileName = ("Release_${currentVersion}.zip" -replace '(^\s+|\s+$)','' -replace '\s+',' ')
    Compress-Archive -Path "$dmlDir\*" -DestinationPath (Join-Path $outputDir $zipFileName) -Force
    Write-Host "DirectML build compressed into $zipFileName."
}

# A failed build must fail the release job here, with its message, not later at the upload of a zip that is not there.
if (-not $buildSucceeded) { exit 1 }
