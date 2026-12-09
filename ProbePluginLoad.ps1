param(
    [string]$StudioDir = $env:TRADOS_STUDIO18_DIR
)

$ErrorActionPreference = "Stop"

if ([string]::IsNullOrWhiteSpace($StudioDir)) {
    $StudioDir = [Environment]::GetEnvironmentVariable("TRADOS_STUDIO18_DIR", "User")
}

$pluginDir = Join-Path $env:APPDATA "Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider"
$pluginDll = Join-Path $pluginDir "TradosLlmProvider.dll"
$logDir = Join-Path $env:APPDATA "Trados\Trados Studio\Studio18\logs"

if (-not (Test-Path -LiteralPath $pluginDll)) {
    throw "Plugin DLL not found: $pluginDll"
}

$resolver = [ResolveEventHandler] {
    param($sender, $eventArgs)

    $name = New-Object Reflection.AssemblyName($eventArgs.Name)
    foreach ($root in @($pluginDir, $StudioDir)) {
        $candidate = Join-Path $root ($name.Name + ".dll")
        if (Test-Path -LiteralPath $candidate) {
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
    $assembly = [Reflection.Assembly]::LoadFrom($pluginDll)
    foreach ($reference in $assembly.GetReferencedAssemblies()) {
        try {
            $loaded = [Reflection.Assembly]::Load($reference)
            Write-Host "OK   $($reference.FullName) -> $($loaded.Location)"
        }
        catch {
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
        Write-Host "ReflectionTypeLoadException: $($_.Exception.Message)"
        foreach ($loaderException in $_.Exception.LoaderExceptions) {
            Write-Host "$($loaderException.GetType().FullName): $($loaderException.Message)"
            if ($loaderException.InnerException) {
                Write-Host "Inner: $($loaderException.InnerException.GetType().FullName): $($loaderException.InnerException.Message)"
            }
        }
    }

    Write-Host ""
    Write-Host "=== Target extension types ==="
    foreach ($typeName in @(
        "TradosLlmProvider.Provider.LlmTranslationProviderFactory",
        "TradosLlmProvider.UI.LlmTranslationProviderWinFormsUI"
    )) {
        try {
            $type = $assembly.GetType($typeName, $true)
            Write-Host "TYPE OK $($type.AssemblyQualifiedName)"
            $instance = [Activator]::CreateInstance($type)
            Write-Host "NEW  OK $($instance.GetType().FullName)"
        }
        catch {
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
        $lines = Get-Content -LiteralPath $latestLog.FullName
        $indexes = for ($i = 0; $i -lt $lines.Count; $i++) {
            if ($lines[$i] -match "Cannot load Third Party plug-in: TradosLlmProvider") {
                $i
            }
        }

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
        Write-Host "No Studio log found under $logDir"
    }
}
finally {
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
}
