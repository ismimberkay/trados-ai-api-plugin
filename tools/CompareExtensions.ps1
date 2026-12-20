$ErrorActionPreference = "Continue"

$roaming = Join-Path $env:APPDATA "Trados\Trados Studio\Studio18"
$roamingAlt = Join-Path $env:APPDATA "Trados\Trados Studio\18"
$local = Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\Studio18"
$localAlt = Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\18"

$studioRoots = @(@($roaming, $roamingAlt, $local, $localAlt) | Where-Object { Test-Path -LiteralPath $_ })

Write-Host "=== Studio data roots found ==="
if ($studioRoots.Count -eq 0) {
    Write-Host "No Trados Studio 18 user plugin directories found."
    return
}
foreach ($r in $studioRoots) { Write-Host "  $r" }

Write-Host ""
Write-Host "=== Our plugin.xml (as installed in Unpacked) ==="
$ourXml = Get-ChildItem -LiteralPath $studioRoots -Recurse -Filter "TradosLlmProvider.plugin.xml" -ErrorAction SilentlyContinue |
    Select-Object -First 1
if ($ourXml) {
    Write-Host "Path: $($ourXml.FullName)"
    Get-Content -LiteralPath $ourXml.FullName
} else {
    Write-Host "NOT FOUND in Unpacked. Our plugin was never unpacked by Studio."
}

Write-Host ""
Write-Host "=== Working OpenAI provider plugin.xml (reference) ==="
$refXml = Get-ChildItem -LiteralPath $studioRoots -Recurse -Filter "*.plugin.xml" -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match "OpenAI" } | Select-Object -First 1
if ($refXml) {
    Write-Host "Path: $($refXml.FullName)"
    Get-Content -LiteralPath $refXml.FullName
} else {
    Write-Host "OpenAI plugin.xml not found."
}

Write-Host ""
Write-Host "=== Working Language Weaver plugin.xml (second reference) ==="
$refXml2 = Get-ChildItem -LiteralPath $studioRoots -Recurse -Filter "*.plugin.xml" -ErrorAction SilentlyContinue |
    Where-Object { $_.FullName -match "Weaver" } | Select-Object -First 1
if ($refXml2) {
    Write-Host "Path: $($refXml2.FullName)"
    Get-Content -LiteralPath $refXml2.FullName
} else {
    Write-Host "Language Weaver plugin.xml not found."
}

Write-Host ""
Write-Host "=== Studio log files (most recent 10) ==="
$logs = Get-ChildItem -LiteralPath $studioRoots -Recurse -Filter "*.log" -File -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 10
foreach ($l in $logs) { Write-Host "  $($l.LastWriteTime)  $($l.FullName)" }

Write-Host ""
Write-Host "=== Log hits for our plugin / extension / type-load errors ==="
foreach ($l in $logs) {
    $hits = Select-String -LiteralPath $l.FullName -ErrorAction SilentlyContinue -Pattern @(
        "TradosLlmProvider",
        "Trados LLM Provider",
        "LlmTranslationProvider",
        "Could not load",
        "FileLoadException",
        "FileNotFoundException",
        "TypeLoadException",
        "ReflectionTypeLoadException",
        "extension",
        "WindowsFormsIntegration",
        "PresentationFramework"
    )
    if ($hits) {
        Write-Host ""
        Write-Host "--- $($l.FullName)"
        $hits | Select-Object -Last 30 | ForEach-Object { Write-Host $_.Line }
    }
}
