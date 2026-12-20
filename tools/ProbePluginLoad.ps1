param(
    [string]$StudioDir = $env:TRADOS_STUDIO18_DIR
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($StudioDir)) {
    $StudioDir = [Environment]::GetEnvironmentVariable("TRADOS_STUDIO18_DIR", "User")
}
if ([string]::IsNullOrWhiteSpace($StudioDir)) {
    $StudioDir = "C:\Program Files (x86)\Trados\Trados Studio\Studio18"
}

$unpackedPluginCandidates = @(
    (Join-Path $env:APPDATA "Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider\TradosLlmProvider.dll"),
    (Join-Path $env:APPDATA "Trados\Trados Studio\18\Plugins\Unpacked\Trados LLM Provider\TradosLlmProvider.dll"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider\TradosLlmProvider.dll"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\18\Plugins\Unpacked\Trados LLM Provider\TradosLlmProvider.dll"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider\TradosLlmProvider.dll"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\18\Plugins\Unpacked\Trados LLM Provider\TradosLlmProvider.dll"),
    (Join-Path $env:APPDATA "Trados\Trados Studio\Studio18\Plugins\Unpacked\TradosLlmProvider\TradosLlmProvider.dll"),
    (Join-Path $env:APPDATA "Trados\Trados Studio\Studio18\Plugins\Unpacked\Trados LLM Provider\TradosLlmProvider.dll"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\Studio18\Plugins\Unpacked\TradosLlmProvider\TradosLlmProvider.dll"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\Studio18\Plugins\Unpacked\Trados LLM Provider\TradosLlmProvider.dll"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\Studio18\Plugins\Unpacked\TradosLlmProvider\TradosLlmProvider.dll"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\Studio18\Plugins\Unpacked\Trados LLM Provider\TradosLlmProvider.dll")
)
$repoRoot = if ((Split-Path -Leaf $PSScriptRoot) -eq "tools") { Split-Path -Parent $PSScriptRoot } else { $PSScriptRoot }
$builtCandidates = @(@(
    (Join-Path $repoRoot "TradosLlmProvider\bin\Release\TradosLlmProvider.dll"),
    (Join-Path $repoRoot "TradosLlmProvider\bin\Debug\TradosLlmProvider.dll")
) | Where-Object { Test-Path -LiteralPath $_ } |
    ForEach-Object { Get-Item -LiteralPath $_ } |
    Sort-Object LastWriteTimeUtc -Descending |
    ForEach-Object { $_.FullName })
$pluginCandidates = @($unpackedPluginCandidates) + @($builtCandidates)
$pluginDll = $pluginCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
$logDir = Join-Path $env:APPDATA "Trados\Trados Studio\Studio18\logs"

if ([string]::IsNullOrWhiteSpace($pluginDll) -or -not (Test-Path -LiteralPath $pluginDll)) {
    throw "Plugin DLL not found in unpacked folders or bin\Release / bin\Debug."
}
$pluginDir = Split-Path -Parent $pluginDll

$assembly = $null
$failureCount = 0
$loadedPluginAssemblies = @{}

$resolver = [ResolveEventHandler] {
    param($sender, $eventArgs)

    $name = New-Object Reflection.AssemblyName($eventArgs.Name)
    if ($name.Name -eq "TradosLlmProvider" -and $assembly) {
        return $assembly
    }
    foreach ($root in @($pluginDir, $StudioDir)) {
        $candidate = Join-Path $root ($name.Name + ".dll")
        if (Test-Path -LiteralPath $candidate) {
            if ($root -eq $pluginDir) {
                if ($loadedPluginAssemblies.ContainsKey($name.Name)) {
                    return $loadedPluginAssemblies[$name.Name]
                }
                $loadedAsm = [Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($candidate))
                $loadedPluginAssemblies[$name.Name] = $loadedAsm
                return $loadedAsm
            }
            return [Reflection.Assembly]::LoadFrom($candidate)
        }
    }

    return $null
}

[AppDomain]::CurrentDomain.add_AssemblyResolve($resolver)

try {
    Write-Host "=== Paths ==="
    Write-Host "StudioDir: $StudioDir"
    Write-Host "PluginDir: $pluginDir"
    Write-Host "PluginDll: $pluginDll"

    Write-Host ""
    Write-Host "=== Assembly references ==="
    $assembly = [Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($pluginDll))
    foreach ($reference in $assembly.GetReferencedAssemblies()) {
        try {
            $loaded = [Reflection.Assembly]::Load($reference)
            $location = if ([string]::IsNullOrWhiteSpace($loaded.Location)) { "[in-memory ($pluginDir)]" } else { $loaded.Location }
            Write-Host "OK   $($reference.FullName) -> $location"
        }
        catch {
            $failureCount++
            Write-Host "FAIL $($reference.FullName)"
            Write-Host "     $($_.Exception.GetType().FullName): $($_.Exception.Message)"
        }
    }

    Write-Host ""
    Write-Host "=== Exported types ==="
    try {
        foreach ($type in $assembly.GetExportedTypes()) {
            Write-Host "OK   $($type.FullName)"
        }
    }
    catch [Reflection.ReflectionTypeLoadException] {
        $failureCount++
        $rtle = $_.Exception -as [Reflection.ReflectionTypeLoadException]
        if (-not $rtle -and $_.Exception.InnerException) {
            $rtle = $_.Exception.InnerException -as [Reflection.ReflectionTypeLoadException]
        }
        Write-Host "ReflectionTypeLoadException: $(if ($rtle) { $rtle.Message } else { $_.Exception.Message })"
        if ($rtle -and $rtle.LoaderExceptions) {
            foreach ($loaderException in @($rtle.LoaderExceptions | Where-Object { $_ -ne $null })) {
                Write-Host "$($loaderException.GetType().FullName): $($loaderException.Message)"
                if ($loaderException.InnerException) {
                    Write-Host "Inner: $($loaderException.InnerException.GetType().FullName): $($loaderException.InnerException.Message)"
                }
            }
        }
    }

    Write-Host ""
    Write-Host "=== Target extension types ==="
    foreach ($typeName in @(
        "TradosLlmProvider.Provider.LlmTranslationProviderFactory",
        "TradosLlmProvider.UI.LlmTranslationProviderWinFormsUI",
        "TradosLlmProvider.UI.LlmEditorRibbonGroup",
        "TradosLlmProvider.UI.ToggleLlmTranslationAction",
        "TradosLlmProvider.UI.RetranslateActiveSegmentAction"
    )) {
        try {
            $type = $assembly.GetType($typeName, $true)
            Write-Host "TYPE OK $($type.AssemblyQualifiedName)"
            $instance = [Activator]::CreateInstance($type)
            Write-Host "NEW  OK $($instance.GetType().FullName)"
        }
        catch {
            $failureCount++
            Write-Host "FAIL $typeName"
            $exception = $_.Exception
            while ($exception) {
                Write-Host "$($exception.GetType().FullName): $($exception.Message)"
                $exception = $exception.InnerException
            }
        }
    }

    Write-Host ""
    Write-Host "=== Latest Studio log context ==="
    $latestLog = Get-ChildItem -LiteralPath $logDir -Filter "*.log" -File -ErrorAction SilentlyContinue |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1

    if ($latestLog) {
        Write-Host "Log: $($latestLog.FullName)"
        $lines = @(Get-Content -LiteralPath $latestLog.FullName)
        $indexes = @(for ($i = 0; $i -lt $lines.Count; $i++) {
            if ($lines[$i] -match "Cannot load Third Party plug-in: TradosLlmProvider") {
                $i
            }
        })

        if ($indexes.Count -gt 0) {
            foreach ($index in @($indexes | Select-Object -Last 2)) {
                $start = [Math]::Max(0, $index - 5)
                $end = [Math]::Min($lines.Count - 1, $index + 25)
                Write-Host "--- Lines $($start + 1)-$($end + 1) ---"
                for ($i = $start; $i -le $end; $i++) {
                    Write-Host $lines[$i]
                }
            }
        }
        else {
            Write-Host "No plug-in load errors found in latest log."
        }
    }
    else {
        Write-Host "No Studio log found under $logDir"
    }
}
finally {
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}

if ($failureCount -gt 0) {
    Write-Host ""
    Write-Host "Probe completed with $failureCount failure(s)."
    exit 1
}
