$ErrorActionPreference = "Stop"

$repoRoot = if ((Split-Path -Leaf $PSScriptRoot) -eq "tools") { Split-Path -Parent $PSScriptRoot } else { $PSScriptRoot }
$out = Join-Path $repoRoot ("_diag\" + (Get-Date -Format "yyyyMMdd-HHmmss"))
New-Item -ItemType Directory -Path $out | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem

$studioRoots = @(
    (Join-Path $env:APPDATA "Trados\Trados Studio\18"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\18"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\18"),
    (Join-Path $env:APPDATA "Trados\Trados Studio\Studio18"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\Studio18"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\Studio18")
)

function Export-PackageParts {
    param([string]$PackagePath, [string]$Target)

    New-Item -ItemType Directory -Path $Target -Force | Out-Null
    $zip = $null
    try {
        $zip = [System.IO.Compression.ZipFile]::OpenRead($PackagePath)
        $entryLines = @($zip.Entries | ForEach-Object { "{0} [{1} bytes]" -f $_.FullName, $_.Length })
        [System.IO.File]::WriteAllLines((Join-Path $Target "_entries.txt"), [string[]]$entryLines, [System.Text.Encoding]::UTF8)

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
    catch {
        $ex = $_.Exception
        if ($ex -is [System.Management.Automation.MethodInvocationException] -and $ex.InnerException) {
            $ex = $ex.InnerException
        }
        [System.IO.File]::WriteAllLines(
            (Join-Path $Target "export-error.txt"),
            [string[]]@("$($ex.GetType().FullName): $($ex.Message)"),
            [System.Text.Encoding]::UTF8
        )
        Write-Warning "Failed to inspect package '$PackagePath': $($ex.Message)"
    }
    finally {
        if ($null -ne $zip) {
            $zip.Dispose()
        }
    }
}

$packageLines = New-Object System.Collections.Generic.List[string]
$referencePackage = $null
$ourPackageCount = 0
foreach ($root in $studioRoots) {
    $packagesDir = Join-Path $root "Plugins\Packages"
    $packageLines.Add("=== $packagesDir [exists: $(Test-Path -LiteralPath $packagesDir)]")
    if (Test-Path -LiteralPath $packagesDir) {
        foreach ($pkg in Get-ChildItem -LiteralPath $packagesDir -Filter *.sdlplugin -File -ErrorAction SilentlyContinue) {
            $packageLines.Add("  $($pkg.Name) [$($pkg.Length) bytes] [$($pkg.LastWriteTime)]")
            if ($pkg.Name -eq "TradosLlmProvider.sdlplugin") {
                $ourPackageCount++
                $targetFolder = if ($ourPackageCount -eq 1) { "our-package" } else { "our-package-$ourPackageCount" }
                Export-PackageParts -PackagePath $pkg.FullName -Target (Join-Path $out $targetFolder)
            }
            elseif ($null -eq $referencePackage -and $pkg.Name -match "OpenAI") {
                $referencePackage = $pkg.FullName
            }
        }
    }
}
[System.IO.File]::WriteAllLines((Join-Path $out "packages.txt"), [string[]]$packageLines.ToArray(), [System.Text.Encoding]::UTF8)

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
                try {
                    $refUnpacked = Join-Path $out "ref-unpacked"
                    New-Item -ItemType Directory -Path $refUnpacked -Force -ErrorAction SilentlyContinue | Out-Null
                    Get-ChildItem -LiteralPath $folder.FullName -File -Force -ErrorAction SilentlyContinue |
                        Where-Object { $_.Name -like "*.plugin.xml" -or $_.Name -eq "pluginpackage.manifest.xml" } |
                        Copy-Item -Destination $refUnpacked -Force -ErrorAction SilentlyContinue
                }
                catch {
                    $unpackedLines.Add("      [WARN] Could not copy reference files from $($folder.FullName): $($_.Exception.Message)")
                }
            }
        }
    }
}
[System.IO.File]::WriteAllLines((Join-Path $out "unpacked.txt"), [string[]]$unpackedLines.ToArray(), [System.Text.Encoding]::UTF8)

$searchRoots = @(@(
    (Join-Path $env:APPDATA "Trados"),
    (Join-Path $env:LOCALAPPDATA "Trados"),
    (Join-Path $env:ProgramData "Trados"),
    (Join-Path $env:APPDATA "SDL"),
    (Join-Path $env:LOCALAPPDATA "SDL"),
    (Join-Path $env:ProgramData "SDL")
) | Where-Object { Test-Path -LiteralPath $_ })

$since = (Get-Date).AddDays(-3)
$recentFiles = if ($searchRoots.Count -gt 0) {
    @($searchRoots | ForEach-Object {
            Get-ChildItem -LiteralPath $_ -Recurse -File -Force -ErrorAction SilentlyContinue
        } | Where-Object { $_.LastWriteTime -ge $since -and $_.Extension -in ".log", ".txt", ".xml", ".config", ".json" } |
        Sort-Object LastWriteTime -Descending)
}
else {
    @()
}

$recentLines = @($recentFiles | Select-Object -First 60 | ForEach-Object { "{0} [{1}] [{2} bytes]" -f $_.FullName, $_.LastWriteTime, $_.Length })
[System.IO.File]::WriteAllLines((Join-Path $out "recent-files.txt"), [string[]]$recentLines, [System.Text.Encoding]::UTF8)

$hitLines = New-Object System.Collections.Generic.List[string]
$pattern = "TradosLlmProvider|Trados LLM Provider|Could not load|FileLoadException|FileNotFoundException|TypeLoadException|ReflectionTypeLoad|PluginPackage|plugin\.xml|sdlplugin"
foreach ($file in $recentFiles | Where-Object { $_.Length -lt 50MB }) {
    $hits = @(Select-String -LiteralPath $file.FullName -Pattern $pattern -ErrorAction SilentlyContinue)
    if ($hits.Count -gt 0) {
        $hitLines.Add("--- $($file.FullName) [$($file.LastWriteTime)]")
        $hits | Select-Object -Last 25 | ForEach-Object { $hitLines.Add("  {0}: {1}" -f $_.LineNumber, $_.Line.Trim()) }
    }
}
[System.IO.File]::WriteAllLines((Join-Path $out "log-hits.txt"), [string[]]$hitLines.ToArray(), [System.Text.Encoding]::UTF8)

Write-Host "Evidence written to: $out"
Get-ChildItem -LiteralPath $out -Recurse -File | ForEach-Object { Write-Host "  $($_.FullName.Substring($out.Length + 1))" }
