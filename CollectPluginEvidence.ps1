$ErrorActionPreference = "Stop"

$out = Join-Path $PSScriptRoot "_diag"
if (Test-Path -LiteralPath $out) {
    Remove-Item -LiteralPath $out -Recurse -Force
}
New-Item -ItemType Directory -Path $out | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem

$studioRoots = @(
    (Join-Path $env:APPDATA "Trados\Trados Studio\18"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\18"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\18")
)

function Export-PackageParts {
    param([string]$PackagePath, [string]$Target)

    New-Item -ItemType Directory -Path $Target -Force | Out-Null
    $zip = [System.IO.Compression.ZipFile]::OpenRead($PackagePath)
    try {
        $zip.Entries | ForEach-Object { "{0} [{1} bytes]" -f $_.FullName, $_.Length } |
            Set-Content -LiteralPath (Join-Path $Target "_entries.txt") -Encoding UTF8

        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -match '\.(xml|rels)$') {
                $dest = Join-Path $Target ($entry.FullName -replace '[\\/]', '__')
                $source = $entry.Open()
                try {
                    $file = [System.IO.File]::Create($dest)
                    try { $source.CopyTo($file) } finally { $file.Dispose() }
                }
                finally {
                    $source.Dispose()
                }
            }
        }
    }
    finally {
        $zip.Dispose()
    }
}

$packageLines = New-Object System.Collections.Generic.List[string]
$referencePackage = $null
foreach ($root in $studioRoots) {
    $packagesDir = Join-Path $root "Plugins\Packages"
    $packageLines.Add("=== $packagesDir [exists: $(Test-Path -LiteralPath $packagesDir)]")
    if (Test-Path -LiteralPath $packagesDir) {
        foreach ($pkg in Get-ChildItem -LiteralPath $packagesDir -Filter *.sdlplugin -File -ErrorAction SilentlyContinue) {
            $packageLines.Add("  $($pkg.Name) [$($pkg.Length) bytes] [$($pkg.LastWriteTime)]")
            if ($pkg.Name -eq "TradosLlmProvider.sdlplugin" -and $root -like "$env:APPDATA*") {
                Export-PackageParts -PackagePath $pkg.FullName -Target (Join-Path $out "our-package")
            }
            elseif ($null -eq $referencePackage -and $pkg.Name -match "OpenAI") {
                $referencePackage = $pkg.FullName
            }
        }
    }
}
$packageLines | Set-Content -LiteralPath (Join-Path $out "packages.txt") -Encoding UTF8

if ($referencePackage) {
    Export-PackageParts -PackagePath $referencePackage -Target (Join-Path $out "ref-package")
}

$unpackedLines = New-Object System.Collections.Generic.List[string]
foreach ($root in $studioRoots) {
    $unpackedDir = Join-Path $root "Plugins\Unpacked"
    $unpackedLines.Add("=== $unpackedDir [exists: $(Test-Path -LiteralPath $unpackedDir)]")
    if (Test-Path -LiteralPath $unpackedDir) {
        foreach ($folder in Get-ChildItem -LiteralPath $unpackedDir -Directory -Force -ErrorAction SilentlyContinue) {
            $unpackedLines.Add("  [DIR] $($folder.Name) [$($folder.LastWriteTime)]")
            foreach ($file in Get-ChildItem -LiteralPath $folder.FullName -File -Force -ErrorAction SilentlyContinue) {
                $unpackedLines.Add("      $($file.Name) [$($file.Length) bytes] [$($file.LastWriteTime)]")
            }
            if ($folder.Name -match "OpenAI") {
                $refUnpacked = Join-Path $out "ref-unpacked"
                New-Item -ItemType Directory -Path $refUnpacked -Force | Out-Null
                Get-ChildItem -LiteralPath $folder.FullName -File -Force |
                    Where-Object { $_.Name -like "*.plugin.xml" -or $_.Name -eq "pluginpackage.manifest.xml" } |
                    Copy-Item -Destination $refUnpacked -Force
            }
        }
    }
}
$unpackedLines | Set-Content -LiteralPath (Join-Path $out "unpacked.txt") -Encoding UTF8

$searchRoots = @(
    (Join-Path $env:APPDATA "Trados"),
    (Join-Path $env:LOCALAPPDATA "Trados"),
    (Join-Path $env:ProgramData "Trados"),
    (Join-Path $env:APPDATA "SDL"),
    (Join-Path $env:LOCALAPPDATA "SDL"),
    (Join-Path $env:ProgramData "SDL")
) | Where-Object { Test-Path -LiteralPath $_ }

$since = (Get-Date).AddDays(-3)
$recentFiles = @($searchRoots | ForEach-Object {
        Get-ChildItem -LiteralPath $_ -Recurse -File -Force -ErrorAction SilentlyContinue
    } | Where-Object { $_.LastWriteTime -ge $since -and $_.Extension -in ".log", ".txt", ".xml", ".config", ".json" } |
    Sort-Object LastWriteTime -Descending)

$recentFiles | Select-Object -First 60 | ForEach-Object { "{0} [{1}] [{2} bytes]" -f $_.FullName, $_.LastWriteTime, $_.Length } |
    Set-Content -LiteralPath (Join-Path $out "recent-files.txt") -Encoding UTF8

$hitLines = New-Object System.Collections.Generic.List[string]
$pattern = "TradosLlmProvider|Trados LLM Provider|Could not load|FileLoadException|FileNotFoundException|TypeLoadException|ReflectionTypeLoad|PluginPackage|plugin\.xml|sdlplugin"
foreach ($file in $recentFiles | Where-Object { $_.Length -lt 50MB }) {
    $hits = @(Select-String -LiteralPath $file.FullName -Pattern $pattern -ErrorAction SilentlyContinue)
    if ($hits.Count -gt 0) {
        $hitLines.Add("--- $($file.FullName) [$($file.LastWriteTime)]")
        $hits | Select-Object -Last 25 | ForEach-Object { $hitLines.Add("  {0}: {1}" -f $_.LineNumber, $_.Line.Trim()) }
    }
}
$hitLines | Set-Content -LiteralPath (Join-Path $out "log-hits.txt") -Encoding UTF8

Write-Host "Evidence written to: $out"
Get-ChildItem -LiteralPath $out -Recurse -File | ForEach-Object { Write-Host "  $($_.FullName.Substring($out.Length + 1))" }
