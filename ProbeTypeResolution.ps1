param(
    [string]$StudioDir = $env:TRADOS_STUDIO18_DIR
)

$ErrorActionPreference = "Continue"

if ([string]::IsNullOrWhiteSpace($StudioDir)) {
    $StudioDir = [Environment]::GetEnvironmentVariable("TRADOS_STUDIO18_DIR", "User")
}
if ([string]::IsNullOrWhiteSpace($StudioDir)) {
    $StudioDir = "C:\Program Files (x86)\Trados\Trados Studio\Studio18"
}

$pluginDir = Join-Path $env:APPDATA "Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider"
$pluginDll = Join-Path $pluginDir "TradosLlmProvider.dll"
$logDir = Join-Path $env:APPDATA "Trados\Trados Studio\Studio18\logs"

Write-Host "=== Process info ==="
Write-Host "Is64BitProcess: $([Environment]::Is64BitProcess)"
Write-Host "StudioDir: $StudioDir"
Write-Host "PluginDir exists: $(Test-Path -LiteralPath $pluginDir)"

Write-Host ""
Write-Host "=== Unpacked folder contents ==="
if (Test-Path -LiteralPath $pluginDir) {
    Get-ChildItem -LiteralPath $pluginDir -Force | ForEach-Object { Write-Host "  $($_.Name) [$($_.Length)]" }
}

if (-not (Test-Path -LiteralPath $pluginDll)) {
    Write-Host "PLUGIN DLL MISSING - stopping."
    return
}

$aqnFactory = "TradosLlmProvider.Provider.LlmTranslationProviderFactory, TradosLlmProvider, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"
$aqnUi = "TradosLlmProvider.UI.LlmTranslationProviderWinFormsUI, TradosLlmProvider, Version=1.0.0.0, Culture=neutral, PublicKeyToken=null"

Write-Host ""
Write-Host "=== A) Type.GetType with assembly-qualified name, NO resolver (Studio-like worst case) ==="
foreach ($aqn in @($aqnFactory, $aqnUi)) {
    try {
        $t = [Type]::GetType($aqn, $false)
        if ($t) { Write-Host "FOUND    $($t.FullName)" } else { Write-Host "NULL     $aqn" }
    }
    catch {
        Write-Host "THROW    $aqn"
        Write-Host "         $($_.Exception.GetType().FullName): $($_.Exception.Message)"
    }
}

Write-Host ""
Write-Host "=== B) Assembly.LoadFrom then Assembly.GetType with simple full type name ==="
$asm = $null
try {
    $asm = [Reflection.Assembly]::LoadFrom($pluginDll)
    Write-Host "Loaded: $($asm.FullName)"
    Write-Host "Location: $($asm.Location)"
}
catch {
    Write-Host "LoadFrom FAILED: $($_.Exception.GetType().FullName): $($_.Exception.Message)"
}

if ($asm) {
    foreach ($simpleName in @(
        "TradosLlmProvider.Provider.LlmTranslationProviderFactory",
        "TradosLlmProvider.UI.LlmTranslationProviderWinFormsUI"
    )) {
        try {
            $t = $asm.GetType($simpleName, $false)
            if ($t) { Write-Host "FOUND    $($t.FullName)" } else { Write-Host "NULL     $simpleName" }
        }
        catch {
            Write-Host "THROW    $simpleName"
            $ex = $_.Exception
            while ($ex) {
                Write-Host "         $($ex.GetType().FullName): $($ex.Message)"
                $ex = $ex.InnerException
            }
        }
    }

    Write-Host ""
    Write-Host "=== C) Type.GetType with assembly-qualified name AFTER LoadFrom (resolver still absent) ==="
    foreach ($aqn in @($aqnFactory, $aqnUi)) {
        $t = [Type]::GetType($aqn, $false)
        if ($t) { Write-Host "FOUND    $($t.FullName)" } else { Write-Host "NULL     $aqn" }
    }

    Write-Host ""
    Write-Host "=== D) Instantiate both types ==="
    foreach ($simpleName in @(
        "TradosLlmProvider.Provider.LlmTranslationProviderFactory",
        "TradosLlmProvider.UI.LlmTranslationProviderWinFormsUI"
    )) {
        try {
            $t = $asm.GetType($simpleName, $true)
            $null = [Activator]::CreateInstance($t)
            Write-Host "NEW OK   $simpleName"
        }
        catch {
            Write-Host "NEW FAIL $simpleName"
            $ex = $_.Exception
            while ($ex) {
                Write-Host "         $($ex.GetType().FullName): $($ex.Message)"
                $ex = $ex.InnerException
            }
        }
    }
}

Write-Host ""
Write-Host "=== E) Assembly identity comparison ==="
Write-Host "Our assembly: $($asm.FullName)"
$referenceDll = Join-Path $env:APPDATA "Trados\Trados Studio\18\Plugins\Unpacked\OpenAI Provider for Trados Studio\OpenAI.Provider.dll"
if (Test-Path -LiteralPath $referenceDll) {
    try {
        $referenceName = [Reflection.AssemblyName]::GetAssemblyName($referenceDll)
        Write-Host "Reference assembly: $($referenceName.FullName)"
    }
    catch {
        Write-Host "Reference identity FAILED: $($_.Exception.GetType().FullName): $($_.Exception.Message)"
    }
}
else {
    Write-Host "Reference assembly not found: $referenceDll"
}

Write-Host ""
Write-Host "=== F) Studio's own PluginFramework view of the plugin ==="
$frameworkDll = Join-Path $StudioDir "Sdl.Core.PluginFramework.dll"
if (Test-Path -LiteralPath $frameworkDll) {
    try {
        $fw = [Reflection.Assembly]::LoadFrom($frameworkDll)
        $loaderType = $fw.GetType("Sdl.Core.PluginFramework.DefaultPluginTypeLoader", $false)
        if ($loaderType) {
            Write-Host "DefaultPluginTypeLoader methods:"
            foreach ($m in $loaderType.GetMethods([Reflection.BindingFlags]::Public -bor [Reflection.BindingFlags]::NonPublic -bor [Reflection.BindingFlags]::Instance -bor [Reflection.BindingFlags]::Static)) {
                if ($m.DeclaringType -eq $loaderType) {
                    Write-Host "  $($m.ReturnType.Name) $($m.Name)($(($m.GetParameters() | ForEach-Object { $_.ParameterType.Name + ' ' + $_.Name }) -join ', '))"
                }
            }
        }
        else {
            Write-Host "DefaultPluginTypeLoader type not found in Sdl.Core.PluginFramework."
        }
    }
    catch {
        Write-Host "Could not reflect PluginFramework: $($_.Exception.Message)"
    }
}
else {
    Write-Host "Sdl.Core.PluginFramework.dll not found at $frameworkDll"
}

Write-Host ""
Write-Host "=== G) FIRST plugin-load failures in newest log, with preceding context ==="
$latestLog = Get-ChildItem -LiteralPath $logDir -Filter "*.log" -File -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending |
    Select-Object -First 1

if ($latestLog) {
    Write-Host "Log: $($latestLog.FullName)"
    $lines = Get-Content -LiteralPath $latestLog.FullName

    $firstIndex = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match "Cannot load Third Party plug-in|Could not instantiate ITranslationProvider") {
            $firstIndex = $i
            break
        }
    }

    if ($firstIndex -ge 0) {
        $start = [Math]::Max(0, $firstIndex - 25)
        $end = [Math]::Min($lines.Count - 1, $firstIndex + 12)
        Write-Host "--- First failure, lines $($start + 1)-$($end + 1) ---"
        for ($i = $start; $i -le $end; $i++) { Write-Host $lines[$i] }
    }
    else {
        Write-Host "No plugin-load failure found in newest log."
    }

    Write-Host ""
    Write-Host "--- All distinct failing type names in this log ---"
    $lines |
        Select-String -Pattern "Cannot load Third Party plug-in: ([^,]+)" |
        ForEach-Object { $_.Matches[0].Groups[1].Value } |
        Group-Object |
        ForEach-Object { Write-Host "  $($_.Count)x $($_.Name)" }

    Write-Host ""
    Write-Host "--- Factory-related lines ---"
    $lines |
        Select-String -Pattern "ITranslationProviderFactory|TranslationProviderFactory|LlmTranslationProviderFactory" |
        Select-Object -Last 15 |
        ForEach-Object { Write-Host $_.Line }
}
else {
    Write-Host "No Studio log found under $logDir"
}
