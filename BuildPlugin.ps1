param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Debug",
    [switch]$Install,
    [switch]$CleanInstall,
    [switch]$Uninstall,
    [switch]$RunTests
)

$ErrorActionPreference = "Stop"

$pluginPackageFileName = "TradosLlmProvider.sdlplugin"
$studioMajorFolder = "18"
$roamingPackagesDir = Join-Path $env:APPDATA "Trados\Trados Studio\$studioMajorFolder\Plugins\Packages"
$packageDirs = @(
    $roamingPackagesDir,
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\$studioMajorFolder\Plugins\Packages"),
    (Join-Path $env:APPDATA "Trados\Trados Studio\Studio$studioMajorFolder\Plugins\Packages"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\Studio$studioMajorFolder\Plugins\Packages"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\$studioMajorFolder\Plugins\Packages"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\Studio$studioMajorFolder\Plugins\Packages")
)
$unpackedRootDirs = @(
    (Join-Path $env:APPDATA "Trados\Trados Studio\$studioMajorFolder\Plugins\Unpacked"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\$studioMajorFolder\Plugins\Unpacked"),
    (Join-Path $env:APPDATA "Trados\Trados Studio\Studio$studioMajorFolder\Plugins\Unpacked"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\Studio$studioMajorFolder\Plugins\Unpacked"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\$studioMajorFolder\Plugins\Unpacked"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\Studio$studioMajorFolder\Plugins\Unpacked")
)
$unpackedFolderNames = @("TradosLlmProvider", "Trados LLM Provider")

function Assert-StudioClosed {
    $running = @(Get-Process -Name "SDLTradosStudio" -ErrorAction SilentlyContinue)
    if ($running.Count -gt 0) {
        throw "Trados Studio is running. Close Studio before installing or removing the plugin."
    }
}

function Remove-InstalledPlugin {
    Assert-StudioClosed

    foreach ($pkgDir in $packageDirs) {
        $installedPackage = Join-Path $pkgDir $pluginPackageFileName
        if (Test-Path -LiteralPath $installedPackage) {
            Remove-Item -LiteralPath $installedPackage -Force
            Write-Host "Removed package: $installedPackage"
        }
    }

    foreach ($unpackedRootDir in $unpackedRootDirs) {
        foreach ($folderName in $unpackedFolderNames) {
            $unpacked = Join-Path $unpackedRootDir $folderName
            if (Test-Path -LiteralPath $unpacked) {
                Remove-Item -LiteralPath $unpacked -Recurse -Force
                Write-Host "Removed unpacked folder: $unpacked"
            }
        }
    }
}

if ($Uninstall) {
    Remove-InstalledPlugin
    Write-Host "Uninstall completed. API keys under $env:LOCALAPPDATA\TradosLlmProvider were kept."
    return
}

# Resolve TRADOS_STUDIO18_DIR
$studioDir = $env:TRADOS_STUDIO18_DIR
if ([string]::IsNullOrWhiteSpace($studioDir)) {
    $studioDir = [Environment]::GetEnvironmentVariable("TRADOS_STUDIO18_DIR", "User")
    if (-not [string]::IsNullOrWhiteSpace($studioDir)) {
        $env:TRADOS_STUDIO18_DIR = $studioDir
    }
}
if ([string]::IsNullOrWhiteSpace($studioDir) -or -not (Test-Path $studioDir)) {
    throw "TRADOS_STUDIO18_DIR is not defined or directory does not exist: '$studioDir'"
}

# Locate MSBuild via vswhere
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) {
    throw "vswhere.exe not found at '$vswhere'"
}
$msbuild = & $vswhere -latest -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($msbuild) -or -not (Test-Path $msbuild)) {
    throw "MSBuild.exe not found via vswhere."
}

$repoRoot = $PSScriptRoot
$slnPath = Join-Path $repoRoot "TradosLlmProvider.sln"
$projectDir = Join-Path $repoRoot "TradosLlmProvider"
$outputDir = Join-Path $projectDir "bin\$Configuration"
$signingKeyPath = Join-Path $projectDir "TradosLlmProvider.snk"

if (-not (Test-Path -LiteralPath $signingKeyPath)) {
    throw "Strong-name key not found: $signingKeyPath. Restore the stable TradosLlmProvider.snk key before building."
}

Write-Host "Building solution ($Configuration) with: $msbuild"
& $msbuild $slnPath /restore /t:Rebuild /p:Configuration=$Configuration /nologo /v:m
if ($LASTEXITCODE -ne 0) {
    throw "MSBuild failed with exit code $LASTEXITCODE"
}

if ($RunTests) {
    $testProject = Join-Path $repoRoot "TradosLlmProvider.Tests\TradosLlmProvider.Tests.csproj"
    & dotnet test $testProject --no-build --configuration $Configuration
    if ($LASTEXITCODE -ne 0) {
        throw "Unit tests failed with exit code $LASTEXITCODE"
    }
}

$dllPath = Join-Path $outputDir "TradosLlmProvider.dll"
$pluginXmlSourcePath = Join-Path $projectDir "TradosLlmProvider.plugin.xml"
$pluginXmlPath = Join-Path $outputDir "TradosLlmProvider.plugin.xml"
$packageManifestPath = Join-Path $projectDir "pluginpackage.manifest.xml"
$resxPath = Join-Path $projectDir "PluginResources.resx"
$pluginResourcesPath = Join-Path $outputDir "TradosLlmProvider.plugin.resources"

foreach ($required in @($dllPath, $pluginXmlSourcePath, $packageManifestPath, $resxPath)) {
    if (-not (Test-Path $required)) {
        throw "Required file not found: $required"
    }
}

$assemblyName = [Reflection.AssemblyName]::GetAssemblyName($dllPath)
$publicKeyToken = ($assemblyName.GetPublicKeyToken() | ForEach-Object { $_.ToString("x2") }) -join ""
if ([string]::IsNullOrWhiteSpace($publicKeyToken)) {
    throw "Built plug-in assembly is not strong-name signed."
}

$assemblyVersion = $assemblyName.Version.ToString()
$escapedVersion = [Regex]::Escape($assemblyVersion)
$pluginXml = [System.IO.File]::ReadAllText($pluginXmlSourcePath)
$ownIdentityPattern = '(TradosLlmProvider, Version=' + $escapedVersion + ', Culture=neutral, PublicKeyToken=)([0-9a-fA-F]{16}|null)'
$pluginXml = [Text.RegularExpressions.Regex]::Replace($pluginXml, $ownIdentityPattern, ('${1}' + $publicKeyToken))
if ($pluginXml -match ('TradosLlmProvider, Version=' + $escapedVersion + ', Culture=neutral, PublicKeyToken=null')) {
    throw "Generated plug-in XML still contains an unsigned TradosLlmProvider identity."
}
if (-not ($pluginXml -match "PublicKeyToken=$publicKeyToken")) {
    throw "Generated plug-in XML does not contain expected PublicKeyToken=$publicKeyToken."
}
[System.IO.File]::WriteAllText($pluginXmlPath, $pluginXml, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Generated signed plug-in identity with PublicKeyToken=$publicKeyToken"

# Compile PluginResources.resx -> TradosLlmProvider.plugin.resources
Add-Type -AssemblyName System.Windows.Forms
$resxReader = New-Object System.Resources.ResXResourceReader($resxPath)
$resWriter = New-Object System.Resources.ResourceWriter($pluginResourcesPath)
try {
    foreach ($entry in $resxReader) {
        $resWriter.AddResource([string]$entry.Key, $entry.Value)
    }
    $resWriter.Generate()
}
finally {
    $resxReader.Close()
    $resWriter.Close()
}

# Load Studio 18 PluginFramework + PackageSupport
Add-Type -Path (Join-Path $studioDir "Sdl.Core.PluginFramework.dll")
Add-Type -Path (Join-Path $studioDir "Sdl.Core.PluginFramework.PackageSupport.dll")

# Validate package manifest before packaging
$manifest = New-Object Sdl.Core.PluginFramework.PackageSupport.PackageManifest($packageManifestPath)
if (-not $manifest.LoadedSucessfully) {
    throw "PackageManifest failed to load: $($manifest.ErrorMessages -join '; ')"
}

$productVersions = New-Object 'System.Collections.Generic.Dictionary[string, Version]'
$productVersions["TradosStudio"] = [Version]"18.0.0.0"
if (-not $manifest.IsValid($productVersions)) {
    throw "PackageManifest is not valid for TradosStudio 18.0.0.0: $($manifest.ErrorMessages -join '; ')"
}

$packagePath = Join-Path $outputDir "TradosLlmProvider.sdlplugin"
if (Test-Path $packagePath) {
    Remove-Item $packagePath -Force
}

$package = New-Object Sdl.Core.PluginFramework.PackageSupport.PluginPackage($packagePath, [System.IO.FileAccess]::ReadWrite)
try {
    $package.PackageManifest.PlugInName = $manifest.PlugInName
    $package.PackageManifest.Version = $manifest.Version
    $package.PackageManifest.Description = $manifest.Description
    $package.PackageManifest.Author = $manifest.Author
    $package.PackageManifest.RequiredProductName = $manifest.RequiredProductName
    $package.PackageManifest.MinRequiredProductVersion = $manifest.MinRequiredProductVersion
    $package.PackageManifest.MaxRequiredProductVersion = $manifest.MaxRequiredProductVersion

    $null = $package.AddPart($dllPath, "")
    $null = $package.AddPart($pluginXmlPath, "")
    $null = $package.AddPart($pluginResourcesPath, "")
    $package.Save()
}
finally {
    $package.Close()
}

Write-Host "Created package: $packagePath"

# Validate generated .sdlplugin by reopening via PluginPackage
$verifyPkg = New-Object Sdl.Core.PluginFramework.PackageSupport.PluginPackage($packagePath, [System.IO.FileAccess]::Read)
try {
    if (-not $verifyPkg.PackageManifest.LoadedSucessfully) {
        throw "Reopened package manifest failed to load: $($verifyPkg.PackageManifest.ErrorMessages -join '; ')"
    }
    if (-not $verifyPkg.PackageManifest.IsValid($productVersions)) {
        throw "Reopened package manifest failed TradosStudio 18.0 validation."
    }
    Write-Host "Verified PluginPackage manifest: $($verifyPkg.PackageManifest.PlugInName) v$($verifyPkg.PackageManifest.Version)"
}
finally {
    $verifyPkg.Close()
}

if ($Install -or $CleanInstall) {
    if ($CleanInstall) {
        Remove-InstalledPlugin
    }
    else {
        Assert-StudioClosed
        $roamingUnpackedRoot = Join-Path $env:APPDATA "Trados\Trados Studio\$studioMajorFolder\Plugins\Unpacked"
        foreach ($folderName in $unpackedFolderNames) {
            $unpacked = Join-Path $roamingUnpackedRoot $folderName
            if (Test-Path -LiteralPath $unpacked) {
                Remove-Item -LiteralPath $unpacked -Recurse -Force
                Write-Host "Removed stale unpacked folder: $unpacked"
            }
        }
    }

    if (-not (Test-Path -LiteralPath $roamingPackagesDir)) {
        New-Item -ItemType Directory -Path $roamingPackagesDir -Force | Out-Null
    }
    $dest = Join-Path $roamingPackagesDir $pluginPackageFileName
    Copy-Item -LiteralPath $packagePath -Destination $dest -Force
    Write-Host "Installed package to: $dest"
}
