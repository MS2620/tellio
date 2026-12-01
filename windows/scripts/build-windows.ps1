<#
.SYNOPSIS
    Builds, tests, publishes, and zips the self-contained Tellio Windows application.
#>
param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$BuildNumber = "0",
    [string]$MarketingVersion = "0.1.0",
    [string]$TmdbToken = "",
    [string]$TraktClientId = "",
    [string]$SentryDsn = "",
    [string]$FeedbackUrl = "",
    [string]$LibraryVersions = "Avalonia 11.3.23 / libmpv / Sentry 7.1.0",
    [string]$PublishDir = "",
    [bool]$SelfContained = $true,
    [switch]$SkipLocalizationCheck,
    [switch]$SkipDownloadMpv,
    [switch]$SkipTests,
    [switch]$NoRestore,
    [switch]$SingleProc
)

$ErrorActionPreference = "Stop"

$windowsRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$repoRoot = Resolve-Path (Join-Path $windowsRoot "..")
$slnPath = Join-Path $windowsRoot "Tellio.sln"
$appProjPath = Join-Path $windowsRoot "src\Tellio.App\Tellio.App.csproj"
$testProjPath = Join-Path $windowsRoot "tests\Tellio.Core.Tests\Tellio.Core.Tests.csproj"
$publishRoot = Join-Path $windowsRoot "publish"
if (-not $PublishDir) {
    $PublishDir = Join-Path $publishRoot $Runtime
}
New-Item -ItemType Directory -Force -Path $publishRoot | Out-Null

$archSuffix = switch ($Runtime) {
    "win-x64"   { "x64" }
    "win-arm64" { "arm64" }
    "win-x86"   { "x86" }
    default     { $Runtime }
}
$zipName = "Tellio-Windows-$archSuffix.zip"
$zipPath = Join-Path $publishRoot $zipName

function Resolve-DotNet10 {
    $candidates = @()
    $userDotNet = Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"
    if (Test-Path $userDotNet) { $candidates += $userDotNet }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { $candidates += $cmd.Source }

    foreach ($exe in ($candidates | Select-Object -Unique)) {
        try {
            $sdks = & $exe --list-sdks 2>$null
            if ($LASTEXITCODE -eq 0 -and ($sdks | Where-Object { $_ -match '^10\.' })) {
                return $exe
            }
        } catch { }
    }
    throw "Could not find a .NET 10 SDK installation. Run dotnet --list-sdks or install .NET 10 SDK."
}

$dotnet = Resolve-DotNet10
Write-Host "Using dotnet: $dotnet ($(& $dotnet --version))"

if (-not $SkipLocalizationCheck) {
    $cmdPy = Get-Command python -ErrorAction SilentlyContinue
    $python = if ($cmdPy) { $cmdPy.Source } else { $null }
    $pyArgs = @()
    if (-not $python) {
        $cmdPyLauncher = Get-Command py -ErrorAction SilentlyContinue
        if ($cmdPyLauncher) {
            $python = $cmdPyLauncher.Source
            $pyArgs = @("-3")
        }
    }
    if (-not $python) {
        throw "Python 3 is required to verify localization catalogs (pass -SkipLocalizationCheck to skip)."
    }
    Write-Host "Verifying Windows localization catalogs..."
    $syncScript = Join-Path $PSScriptRoot "sync-localization.py"
    & $python @pyArgs $syncScript --verify
    if ($LASTEXITCODE -ne 0) { throw "Localization verification failed." }
}

if (-not $SkipDownloadMpv) {
    & (Join-Path $PSScriptRoot "get-libmpv.ps1")
}

$nativeDll = Join-Path $windowsRoot "src\Tellio.App\Native\libmpv-2.dll"
if (-not (Test-Path $nativeDll)) {
    Write-Warning "libmpv-2.dll was not found at $nativeDll. Video playback will not work until get-libmpv.ps1 is run."
}

$commonBuildArgs = @("-c", $Configuration)
if ($SingleProc) { $commonBuildArgs += "-m:1" }
if ($NoRestore) { $commonBuildArgs += "--no-restore" }

function Format-MsBuildValue([string]$Value) {
    return ($Value -replace '%', '%25' -replace ';', '%3B' -replace ',', '%2C')
}

$metaProps = @(
    "-p:TellioMarketingVersion=$(Format-MsBuildValue $MarketingVersion)"
    "-p:TellioBuildNumber=$(Format-MsBuildValue $BuildNumber)"
)
if ($TmdbToken)       { $metaProps += "-p:TellioTmdbToken=$(Format-MsBuildValue $TmdbToken)" }
if ($TraktClientId)   { $metaProps += "-p:TellioTraktClientId=$(Format-MsBuildValue $TraktClientId)" }
if ($SentryDsn)       { $metaProps += "-p:TellioSentryDsn=$(Format-MsBuildValue $SentryDsn)" }
if ($FeedbackUrl)     { $metaProps += "-p:TellioFeedbackUrl=$(Format-MsBuildValue $FeedbackUrl)" }
if ($LibraryVersions) { $metaProps += "-p:TellioLibraryVersions=$(Format-MsBuildValue $LibraryVersions)" }

if (-not $NoRestore) {
    Write-Host "Restoring Tellio.sln..."
    $restoreArgs = @("restore", $slnPath)
    if ($SingleProc) { $restoreArgs += "-m:1" }
    & $dotnet @restoreArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed." }

    Write-Host "Restoring Tellio.App for $Runtime..."
    $ridRestoreArgs = @("restore", $appProjPath, "-r", $Runtime)
    if ($SingleProc) { $ridRestoreArgs += "-m:1" }
    & $dotnet @ridRestoreArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore ($Runtime) failed." }
}

if (-not $SkipTests) {
    Write-Host "Running Tellio.Core.Tests..."
    $testArgs = @("test", $testProjPath, "-c", $Configuration, "--no-restore")
    if ($SingleProc) { $testArgs += "-m:1" }
    & $dotnet @testArgs
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed." }
}

if (Test-Path $PublishDir) {
    try {
        Remove-Item $PublishDir -Recurse -Force
    } catch {
        throw "Could not clear $PublishDir (close any running Tellio.exe instance and retry): $_"
    }
}
New-Item -ItemType Directory -Force -Path $PublishDir | Out-Null

$selfContainedFlag = if ($SelfContained) { "true" } else { "false" }
Write-Host "Publishing Tellio.App ($Runtime, SelfContained=$selfContainedFlag) -> $PublishDir"
$publishArgs = @(
    "publish", $appProjPath,
    "-c", $Configuration,
    "-r", $Runtime,
    "--self-contained", $selfContainedFlag,
    "-o", $PublishDir
)
if ($SingleProc) { $publishArgs += "-m:1" }
if ($NoRestore) { $publishArgs += "--no-restore" }
$publishArgs += $metaProps

& $dotnet @publishArgs
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed." }

# Remove redundant localization verification or temp files if any; create zip archive
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $PublishDir,
    $zipPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false
)

$zipInfo = Get-Item $zipPath
$sizeMb = [Math]::Round($zipInfo.Length / 1MB, 1)
Write-Host "Packaged Windows release archive: $zipPath ($sizeMb MB)"

# Installer: one Tellio-Setup-x64.exe for people to download (needs Inno Setup 6; the GitHub
# Windows runner has it). Locally it's skipped with a note if Inno Setup isn't installed.
$iscc = Get-Command iscc -ErrorAction SilentlyContinue
if (-not $iscc) {
    foreach ($candidate in @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")) {
        if (Test-Path $candidate) { $iscc = Get-Item $candidate; break }
    }
}
if ($iscc) {
    $issPath = Join-Path $windowsRoot "installer\Tellio.iss"
    $installerVersion = "$MarketingVersion.$BuildNumber"
    & $iscc.Source "/Qp" "/DAppVersion=$installerVersion" "/DSourceDir=$PublishDir" "/DOutputDir=$publishRoot" $issPath
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed to build the installer." }
    $setup = Get-Item (Join-Path $publishRoot "Tellio-Setup-x64.exe")
    Write-Host "Built installer: $($setup.FullName) ($([Math]::Round($setup.Length / 1MB, 1)) MB)"
} else {
    Write-Host "Inno Setup 6 not found: skipped the installer (install it from https://jrsoftware.org/isinfo.php to build one)."
}
