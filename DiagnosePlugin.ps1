param(
    [string]$StudioDir = $env:TRADOS_STUDIO18_DIR
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($StudioDir)) {
    $StudioDir = [Environment]::GetEnvironmentVariable("TRADOS_STUDIO18_DIR", "User")
}

$roamingStudioRoot = Join-Path $env:APPDATA "Trados\Trados Studio\18"
$localStudioRoot = Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\18"

$packageCandidates = @(
    (Join-Path $roamingStudioRoot "Plugins\Packages\TradosLlmProvider.sdlplugin"),
    (Join-Path $localStudioRoot "Plugins\Packages\TradosLlmProvider.sdlplugin")
)

$unpackedRoots = @(
    (Join-Path $roamingStudioRoot "Plugins\Unpacked"),
    (Join-Path $localStudioRoot "Plugins\Unpacked")
)

Write-Host "=== Paths ==="
Write-Host "StudioDir: $StudioDir"
foreach ($pkg in $packageCandidates) {
    Write-Host "Package: $pkg  [exists: $(Test-Path -LiteralPath $pkg)]"
}

foreach ($pkg in $packageCandidates) {
    if (Test-Path -LiteralPath $pkg) {
        Write-Host ""
        Write-Host "=== Package entries: $pkg ==="
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $archive = [System.IO.Compression.ZipFile]::OpenRead($pkg)
        try {
            foreach ($entry in $archive.Entries) {
                Write-Host "$($entry.FullName) [$($entry.Length) bytes]"
            }
        }
        finally {
            $archive.Dispose()
        }
    }
}

foreach ($unpackedRoot in $unpackedRoots) {
    Write-Host ""
    Write-Host "=== Unpacked root: $unpackedRoot  [exists: $(Test-Path -LiteralPath $unpackedRoot)] ==="
    if (Test-Path -LiteralPath $unpackedRoot) {
        Get-ChildItem -LiteralPath $unpackedRoot -Directory -Force -ErrorAction SilentlyContinue |
            ForEach-Object { Write-Host "  [DIR] $($_.Name)" }

        $ourFolder = Get-ChildItem -LiteralPath $unpackedRoot -Directory -Force -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -match "TradosLlmProvider|Trados LLM Provider" }
        foreach ($folder in $ourFolder) {
            Write-Host ""
            Write-Host "  --- Contents of $($folder.FullName) ---"
            Get-ChildItem -LiteralPath $folder.FullName -Recurse -Force -ErrorAction SilentlyContinue |
                ForEach-Object { Write-Host "    $($_.FullName.Substring($folder.FullName.Length + 1))" }
        }
    }
}

Write-Host ""
Write-Host "=== Reference working plugin: how a good one looks ==="
$refRoot = Join-Path $roamingStudioRoot "Plugins\Unpacked"
if (Test-Path -LiteralPath $refRoot) {
    $ref = Get-ChildItem -LiteralPath $refRoot -Directory -Force -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match "OpenAI" } | Select-Object -First 1
    if ($ref) {
        Write-Host "Folder: $($ref.FullName)"
        Get-ChildItem -LiteralPath $ref.FullName -Force -ErrorAction SilentlyContinue |
            ForEach-Object { Write-Host "  $($_.Name)" }
    }
}

Write-Host ""
Write-Host "=== Assembly versions ==="
foreach ($dllName in @("Sdl.Core.PluginFramework.dll", "Sdl.LanguagePlatform.TranslationMemoryApi.dll")) {
    $dllPath = Join-Path $StudioDir $dllName
    if (Test-Path -LiteralPath $dllPath) {
        $assemblyName = [Reflection.AssemblyName]::GetAssemblyName($dllPath)
        Write-Host "${dllName}: $($assemblyName.FullName)"
    }
    else {
        Write-Host "${dllName}: NOT FOUND"
    }
}

Write-Host ""
Write-Host "=== Our built DLL identity ==="
$builtDll = Join-Path $PSScriptRoot "TradosLlmProvider\bin\Debug\TradosLlmProvider.dll"
if (Test-Path -LiteralPath $builtDll) {
    $builtName = [Reflection.AssemblyName]::GetAssemblyName($builtDll)
    Write-Host "TradosLlmProvider.dll: $($builtName.FullName)"
}
else {
    Write-Host "Built DLL not found at $builtDll"
}

Write-Host ""
Write-Host "=== Recent diagnostic/log hits ==="
$diagnosticFiles = @()
foreach ($root in @($roamingStudioRoot, $localStudioRoot)) {
    if (Test-Path -LiteralPath $root) {
        $diagnosticFiles += Get-ChildItem -LiteralPath $root -Recurse -File -ErrorAction SilentlyContinue |
            Where-Object { $_.Extension -in ".log", ".txt" } |
            Sort-Object LastWriteTime -Descending |
            Select-Object -First 40
    }
}

$diagnosticFiles = @($diagnosticFiles | Sort-Object FullName -Unique)
foreach ($file in $diagnosticFiles) {
    $hits = @(Select-String -LiteralPath $file.FullName -Pattern "TradosLlmProvider|Trados LLM Provider|PluginManager|Could not load|FileLoadException|FileNotFoundException|TypeLoadException|ReflectionTypeLoad" -ErrorAction SilentlyContinue)
    if ($hits.Count -gt 0) {
        Write-Host "--- $($file.FullName) [$($file.LastWriteTime)]"
        $hits | Select-Object -Last 15 | ForEach-Object { Write-Host $_.Line }
    }
}
