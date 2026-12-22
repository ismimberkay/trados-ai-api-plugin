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

    $programDataRoot = $env:ProgramData

    foreach ($pkgDir in $packageDirs) {
        $installedPackage = Join-Path $pkgDir $pluginPackageFileName
        if (Test-Path -LiteralPath $installedPackage) {
            $isProgramData = (-not [string]::IsNullOrWhiteSpace($programDataRoot)) -and
                $installedPackage.StartsWith($programDataRoot, [System.StringComparison]::OrdinalIgnoreCase)
            try {
                Remove-Item -LiteralPath $installedPackage -Force
                Write-Host "Removed package: $installedPackage"
            }
            catch {
                if ($isProgramData -and ($_.Exception -is [System.UnauthorizedAccessException] -or $_.CategoryInfo.Reason -eq "UnauthorizedAccessException")) {
                    Write-Warning "Skipped machine-wide path (run elevated to remove): $installedPackage"
                }
                else {
                    throw
                }
            }
        }
    }

    foreach ($unpackedRootDir in $unpackedRootDirs) {
        foreach ($folderName in $unpackedFolderNames) {
            $unpacked = Join-Path $unpackedRootDir $folderName
            if (Test-Path -LiteralPath $unpacked) {
                $isProgramData = (-not [string]::IsNullOrWhiteSpace($programDataRoot)) -and
                    $unpacked.StartsWith($programDataRoot, [System.StringComparison]::OrdinalIgnoreCase)
                try {
                    Remove-Item -LiteralPath $unpacked -Recurse -Force
                    Write-Host "Removed unpacked folder: $unpacked"
                }
                catch {
                    if ($isProgramData -and ($_.Exception -is [System.UnauthorizedAccessException] -or $_.CategoryInfo.Reason -eq "UnauthorizedAccessException")) {
                        Write-Warning "Skipped machine-wide path (run elevated to remove): $unpacked"
                    }
                    else {
                        throw
                    }
                }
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
if ([string]::IsNullOrWhiteSpace($studioDir)) {
    $studioDir = "C:\Program Files (x86)\Trados\Trados Studio\Studio18"
    $env:TRADOS_STUDIO18_DIR = $studioDir
}
if ([string]::IsNullOrWhiteSpace($studioDir) -or -not (Test-Path -LiteralPath $studioDir)) {
    throw "TRADOS_STUDIO18_DIR is not defined or directory does not exist: '$studioDir'"
}

# Locate MSBuild via vswhere
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path -LiteralPath $vswhere)) {
    throw "vswhere.exe not found at '$vswhere'"
}
$msbuild = & $vswhere -latest -products * -requires Microsoft.Component.MSBuild -find "MSBuild\**\Bin\MSBuild.exe" | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($msbuild) -or -not (Test-Path -LiteralPath $msbuild)) {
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

$dllPath = Join-Path $outputDir "TradosLlmProvider.dll"
$pluginXmlSourcePath = Join-Path $projectDir "TradosLlmProvider.plugin.xml"
$pluginXmlPath = Join-Path $outputDir "TradosLlmProvider.plugin.xml"
$packageManifestPath = Join-Path $projectDir "pluginpackage.manifest.xml"
$resxPath = Join-Path $projectDir "PluginResources.resx"
$pluginResourcesPath = Join-Path $outputDir "TradosLlmProvider.plugin.resources"

foreach ($required in @($dllPath, $pluginXmlSourcePath, $packageManifestPath, $resxPath)) {
    if (-not (Test-Path -LiteralPath $required)) {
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
[xml]$pluginXmlDoc = $pluginXml
$pluginXmlVersion = $pluginXmlDoc.plugin.version
if ($pluginXmlVersion -ne $assemblyVersion) {
    throw "TradosLlmProvider.plugin.xml version '$pluginXmlVersion' does not match assembly version '$assemblyVersion'."
}
$identityScanPattern = 'TradosLlmProvider,\s*Version=([^,\s"]+),\s*Culture=neutral,\s*PublicKeyToken=([0-9a-fA-F]{16}|null)'
$identityMatches = [Text.RegularExpressions.Regex]::Matches($pluginXml, $identityScanPattern)
if ($identityMatches.Count -eq 0) {
    throw "TradosLlmProvider.plugin.xml does not contain any TradosLlmProvider assembly identities."
}
foreach ($m in $identityMatches) {
    if ($m.Groups[1].Value -ne $assemblyVersion) {
        throw "TradosLlmProvider.plugin.xml contains stale extension assembly version '$($m.Groups[1].Value)' (expected '$assemblyVersion')."
    }
}
$ownIdentityPattern = '(TradosLlmProvider,\s*Version=' + $escapedVersion + ',\s*Culture=neutral,\s*PublicKeyToken=)([0-9a-fA-F]{16}|null)'
$pluginXml = [Text.RegularExpressions.Regex]::Replace($pluginXml, $ownIdentityPattern, ('${1}' + $publicKeyToken))
$updatedIdentityMatches = [Text.RegularExpressions.Regex]::Matches($pluginXml, $identityScanPattern)
if ($updatedIdentityMatches.Count -ne $identityMatches.Count) {
    throw "Generated plug-in XML identity count changed unexpectedly (expected $($identityMatches.Count), found $($updatedIdentityMatches.Count))."
}
foreach ($m in $updatedIdentityMatches) {
    if ($m.Groups[2].Value -eq "null") {
        throw "Generated plug-in XML still contains an unsigned TradosLlmProvider identity."
    }
    if ($m.Groups[2].Value -ne $publicKeyToken) {
        throw "Generated plug-in XML does not contain expected PublicKeyToken=$publicKeyToken (found '$($m.Groups[2].Value)')."
    }
}
[System.IO.File]::WriteAllText($pluginXmlPath, $pluginXml, (New-Object System.Text.UTF8Encoding($false)))
Write-Host "Generated strong-name assembly identity with PublicKeyToken=$publicKeyToken (note: .sdlplugin package is not RWS AppStore-signed)"

# Compile PluginResources.resx -> TradosLlmProvider.plugin.resources
Add-Type -AssemblyName System.Windows.Forms
$resxReader = New-Object System.Resources.ResXResourceReader($resxPath)
try {
    $resWriter = New-Object System.Resources.ResourceWriter($pluginResourcesPath)
    try {
        foreach ($entry in $resxReader) {
            $resWriter.AddResource([string]$entry.Key, $entry.Value)
        }
        $resWriter.Generate()
    }
    finally {
        $resWriter.Close()
    }
}
finally {
    $resxReader.Close()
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
if ($manifest.Version.ToString() -ne $assemblyVersion) {
    throw "pluginpackage.manifest.xml version '$($manifest.Version)' does not match assembly version '$assemblyVersion'."
}

$packagePath = Join-Path $outputDir "TradosLlmProvider.sdlplugin"
if (Test-Path -LiteralPath $packagePath) {
    Remove-Item -LiteralPath $packagePath -Force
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

if ($RunTests) {
    $testProject = Join-Path $repoRoot "TradosLlmProvider.Tests\TradosLlmProvider.Tests.csproj"
    & dotnet test $testProject --no-build --configuration $Configuration
    if ($LASTEXITCODE -ne 0) {
        throw "Unit tests failed with exit code $LASTEXITCODE"
    }
}

if ($Install -or $CleanInstall) {
    if ($CleanInstall) {
        Remove-InstalledPlugin
    }
    else {
        Assert-StudioClosed

        $programDataRoot = $env:ProgramData
        $stalePackageDirs = @(
            (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\$studioMajorFolder\Plugins\Packages"),
            (Join-Path $env:APPDATA "Trados\Trados Studio\Studio$studioMajorFolder\Plugins\Packages"),
            (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\Studio$studioMajorFolder\Plugins\Packages"),
            (Join-Path $env:ProgramData "Trados\Trados Studio\$studioMajorFolder\Plugins\Packages"),
            (Join-Path $env:ProgramData "Trados\Trados Studio\Studio$studioMajorFolder\Plugins\Packages")
        )
        foreach ($pkgDir in $stalePackageDirs) {
            $stalePackage = Join-Path $pkgDir $pluginPackageFileName
            if (Test-Path -LiteralPath $stalePackage) {
                $isProgramData = (-not [string]::IsNullOrWhiteSpace($programDataRoot)) -and
                    $pkgDir.StartsWith($programDataRoot, [System.StringComparison]::OrdinalIgnoreCase)
                try {
                    Remove-Item -LiteralPath $stalePackage -Force
                    Write-Host "Removed stale package: $stalePackage"
                }
                catch {
                    if ($isProgramData -and ($_.Exception -is [System.UnauthorizedAccessException] -or $_.CategoryInfo.Reason -eq "UnauthorizedAccessException")) {
                        Write-Warning "Skipped machine-wide package (run elevated to remove): $stalePackage"
                    }
                    else {
                        throw
                    }
                }
            }
        }

        foreach ($unpackedRoot in $unpackedRootDirs) {
            foreach ($folderName in $unpackedFolderNames) {
                $unpacked = Join-Path $unpackedRoot $folderName
                if (Test-Path -LiteralPath $unpacked) {
                    $isProgramData = (-not [string]::IsNullOrWhiteSpace($programDataRoot)) -and
                        $unpacked.StartsWith($programDataRoot, [System.StringComparison]::OrdinalIgnoreCase)
                    try {
                        Remove-Item -LiteralPath $unpacked -Recurse -Force
                        Write-Host "Removed stale unpacked folder: $unpacked"
                    }
                    catch {
                        if ($isProgramData -and ($_.Exception -is [System.UnauthorizedAccessException] -or $_.CategoryInfo.Reason -eq "UnauthorizedAccessException")) {
                            Write-Warning "Skipping ProgramData unpacked folder (requires administrator privileges): $unpacked"
                        }
                        else {
                            throw
                        }
                    }
                }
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
