<#
.SYNOPSIS
    Downloads a Windows x64 libmpv-2.dll build (shinchiro/mpv-winbuild-cmake) and Anime4K shaders
    into windows/src/Tellio.App/Native/ for local runs and CI builds.
#>
param(
    [string]$Destination = (Join-Path $PSScriptRoot "..\src\Tellio.App\Native")
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
New-Item -ItemType Directory -Force -Path $Destination | Out-Null

$targetDll = Join-Path $Destination "libmpv-2.dll"
if (Test-Path $targetDll) {
    Write-Host "libmpv-2.dll already present at $targetDll"
} else {
    Write-Host "Fetching latest shinchiro mpv-dev-x86_64 release metadata..."
    $headers = @{ "User-Agent" = "Tellio-Windows-Build" }
    if ($env:GITHUB_TOKEN) {
        $headers["Authorization"] = "Bearer $($env:GITHUB_TOKEN)"
    }
    $release = Invoke-RestMethod -Uri "https://api.github.com/repos/shinchiro/mpv-winbuild-cmake/releases/latest" -Headers $headers
    $asset = $release.assets | Where-Object { $_.name -match "mpv-dev-x86_64-.*\.7z$" -and $_.name -notmatch "v3" } | Select-Object -First 1
    if (-not $asset) {
        $asset = $release.assets | Where-Object { $_.name -match "mpv-dev-x86_64.*\.7z$" } | Select-Object -First 1
    }
    if (-not $asset) {
        throw "Could not find an mpv-dev-x86_64 .7z asset in shinchiro/mpv-winbuild-cmake latest release."
    }

    $tmpDir = Join-Path ([System.IO.Path]::GetTempPath()) ("tellio-mpv-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force -Path $tmpDir | Out-Null
    $archive = Join-Path $tmpDir $asset.name
    Write-Host "Downloading $($asset.name)..."
    Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $archive

    $cmd7z = Get-Command 7z -ErrorAction SilentlyContinue
    $sevenZip = if ($cmd7z) { $cmd7z.Source } else { $null }
    if (-not $sevenZip -and (Test-Path "C:\Program Files\7-Zip\7z.exe")) { $sevenZip = "C:\Program Files\7-Zip\7z.exe" }
    New-Item -ItemType Directory -Force -Path "$tmpDir\extracted" | Out-Null
    if ($sevenZip) {
        & $sevenZip x $archive "-o$tmpDir\extracted" -y | Out-Null
    } elseif (Get-Command tar -ErrorAction SilentlyContinue) {
        & tar -xf $archive -C "$tmpDir\extracted"
    } else {
        throw "7-Zip or bsdtar (tar.exe) is required to extract $($asset.name)."
    }
    $dll = Get-ChildItem -Path "$tmpDir\extracted" -Recurse -Filter "libmpv-2.dll" | Select-Object -First 1
    if (-not $dll) {
        throw "libmpv-2.dll was not found inside $($asset.name)"
    }
    Copy-Item $dll.FullName $targetDll -Force
    Remove-Item $tmpDir -Recurse -Force
    Write-Host "Installed libmpv-2.dll -> $targetDll"
}

$targetVulkan = Join-Path $Destination "vulkan-1.dll"
if (Test-Path $targetVulkan) {
    Write-Host "vulkan-1.dll already present at $targetVulkan"
} else {
    Write-Host "Fetching LunarG Vulkan Runtime metadata (needed by libmpv-2.dll when system Vulkan drivers are absent)..."
    $vkFiles = Invoke-RestMethod -Uri "https://vulkan.lunarg.com/sdk/files.json" -Headers @{ "User-Agent" = "Tellio-Windows-Build" }
    $vkVer = $null
    $vkAsset = $null
    foreach ($prop in $vkFiles.windows.PSObject.Properties) {
        $hit = $prop.Value.files | Where-Object { $_.file_name -match "^VulkanRT-X64-.*-Components\.zip$" } | Select-Object -First 1
        if ($hit) {
            $vkVer = $prop.Name
            $vkAsset = $hit.file_name
            break
        }
    }
    if (-not $vkVer -or -not $vkAsset) {
        throw "Could not find a VulkanRT-X64-Components.zip entry in vulkan.lunarg.com/sdk/files.json."
    }

    $vkTmp = Join-Path ([System.IO.Path]::GetTempPath()) ("tellio-vulkan-" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force -Path $vkTmp | Out-Null
    $vkZip = Join-Path $vkTmp $vkAsset
    $vkUrl = "https://sdk.lunarg.com/sdk/download/$vkVer/windows/$vkAsset"
    Write-Host "Downloading $vkAsset..."
    Invoke-WebRequest -Uri $vkUrl -OutFile $vkZip -Headers @{ "User-Agent" = "Tellio-Windows-Build" }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [System.IO.Compression.ZipFile]::OpenRead($vkZip)
    try {
        $vkEntry = $zip.Entries | Where-Object { $_.FullName -match "/x64/vulkan-1\.dll$" } | Select-Object -First 1
        if (-not $vkEntry) { throw "x64/vulkan-1.dll not found inside $vkAsset" }
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($vkEntry, $targetVulkan, $true)
        $licEntry = $zip.Entries | Where-Object { $_.FullName -match "VulkanRT-License\.txt$" } | Select-Object -First 1
        if ($licEntry) {
            [System.IO.Compression.ZipFileExtensions]::ExtractToFile($licEntry, (Join-Path $Destination "VulkanRT-License.txt"), $true)
        }
    } finally {
        $zip.Dispose()
    }
    Remove-Item $vkTmp -Recurse -Force
    Write-Host "Installed vulkan-1.dll -> $targetVulkan"
}

$shaderDir = Join-Path $Destination "shaders"
New-Item -ItemType Directory -Force -Path $shaderDir | Out-Null
$anime4k = Join-Path $shaderDir "Anime4K_Upscale_CNN_x2_M.glsl"
if (-not (Test-Path $anime4k)) {
    try {
        Invoke-WebRequest -Uri "https://raw.githubusercontent.com/bloc97/Anime4K/master/glsl/Upscale/Anime4K_Upscale_CNN_x2_M.glsl" -OutFile $anime4k
        Write-Host "Downloaded Anime4K shader -> $anime4k"
    } catch {
        Write-Warning "Could not download optional Anime4K shader: $_"
    }
}
