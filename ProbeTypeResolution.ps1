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

$pluginRoots = @(
    (Join-Path $env:APPDATA "Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider"),
    (Join-Path $env:APPDATA "Trados\Trados Studio\18\Plugins\Unpacked\Trados LLM Provider"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\18\Plugins\Unpacked\Trados LLM Provider"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\18\Plugins\Unpacked\Trados LLM Provider"),
    (Join-Path $env:APPDATA "Trados\Trados Studio\Studio18\Plugins\Unpacked\TradosLlmProvider"),
    (Join-Path $env:APPDATA "Trados\Trados Studio\Studio18\Plugins\Unpacked\Trados LLM Provider"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\Studio18\Plugins\Unpacked\TradosLlmProvider"),
    (Join-Path $env:LOCALAPPDATA "Trados\Trados Studio\Studio18\Plugins\Unpacked\Trados LLM Provider"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\Studio18\Plugins\Unpacked\TradosLlmProvider"),
    (Join-Path $env:ProgramData "Trados\Trados Studio\Studio18\Plugins\Unpacked\Trados LLM Provider")
)
$pluginDir = $pluginRoots | Where-Object { Test-Path -LiteralPath (Join-Path $_ "TradosLlmProvider.dll") } | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($pluginDir)) {
    $pluginDir = $pluginRoots[0]
}
$pluginDll = Join-Path $pluginDir "TradosLlmProvider.dll"
$logDir = Join-Path $env:APPDATA "Trados\Trados Studio\Studio18\logs"

Write-Host "=== Process info ==="
Write-Host "Is64BitProcess: $([Environment]::Is64BitProcess)"
Write-Host "StudioDir: $StudioDir"
Write-Host "PluginDir: $pluginDir"
Write-Host "PluginDir exists: $(Test-Path -LiteralPath $pluginDir)"

Write-Host ""
Write-Host "=== Unpacked folder contents ==="
if (Test-Path -LiteralPath $pluginDir) {
    Get-ChildItem -LiteralPath $pluginDir -Force | ForEach-Object { Write-Host "  $($_.Name) [$($_.Length)]" }
}

if (-not (Test-Path -LiteralPath $pluginDll)) {
    Write-Host "PLUGIN DLL MISSING - stopping."
    exit 1
}

$dllIdentity = [Reflection.AssemblyName]::GetAssemblyName($pluginDll)
$dllVersion = $dllIdentity.Version.ToString()
$dllPktBytes = $dllIdentity.GetPublicKeyToken()
$dllPkt = if ($dllPktBytes -and $dllPktBytes.Length -gt 0) { ($dllPktBytes | ForEach-Object { $_.ToString("x2") }) -join "" } else { "null" }

$extensionTypeNames = @(
    "TradosLlmProvider.Provider.LlmTranslationProviderFactory",
    "TradosLlmProvider.UI.LlmTranslationProviderWinFormsUI",
    "TradosLlmProvider.UI.LlmEditorRibbonGroup",
    "TradosLlmProvider.UI.ToggleLlmTranslationAction",
    "TradosLlmProvider.UI.RetranslateActiveSegmentAction"
)
$extensionAqns = @($extensionTypeNames | ForEach-Object {
    "$_, TradosLlmProvider, Version=$dllVersion, Culture=neutral, PublicKeyToken=$dllPkt"
})

Write-Host ""
Write-Host "=== A) Type.GetType with assembly-qualified name, NO resolver (Studio-like worst case) ==="
foreach ($aqn in $extensionAqns) {
    try {
        $t = [Type]::GetType($aqn, $false)
        if ($t) { Write-Host "FOUND    $($t.FullName)" } else { Write-Host "NULL     $aqn" }
    }
    catch {
        Write-Host "THROW    $aqn"
        Write-Host "         $($_.Exception.GetType().FullName): $($_.Exception.Message)"
    }
}

$asm = $null
$failureCount = 0
$loadedPluginAssemblies = @{}

$resolver = [ResolveEventHandler] {
    param($sender, $eventArgs)

    $name = New-Object Reflection.AssemblyName($eventArgs.Name)
    if ($name.Name -eq "TradosLlmProvider" -and $asm) {
        return $asm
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
    Write-Host ""
    Write-Host "=== B) Assembly.Load(bytes) then Assembly.GetType with simple full type name ==="
    try {
        $asm = [Reflection.Assembly]::Load([System.IO.File]::ReadAllBytes($pluginDll))
        Write-Host "Loaded: $($asm.FullName)"
        Write-Host "Source: $pluginDll"
    }
    catch {
        $failureCount++
        Write-Host "Assembly.Load FAILED: $($_.Exception.GetType().FullName): $($_.Exception.Message)"
    }

    if ($asm) {
        foreach ($simpleName in $extensionTypeNames) {
            try {
                $t = $asm.GetType($simpleName, $false)
                if ($t) {
                    Write-Host "FOUND    $($t.FullName)"
                }
                else {
                    $failureCount++
                    Write-Host "NULL     $simpleName"
                }
            }
            catch {
                $failureCount++
                Write-Host "THROW    $simpleName"
                $ex = $_.Exception
                while ($ex) {
                    Write-Host "         $($ex.GetType().FullName): $($ex.Message)"
                    $ex = $ex.InnerException
                }
            }
        }

        Write-Host ""
        Write-Host "=== C) Type.GetType with assembly-qualified name AFTER Assembly.Load (with resolver) ==="
        foreach ($aqn in $extensionAqns) {
            $t = [Type]::GetType($aqn, $false)
            if ($t) {
                Write-Host "FOUND    $($t.FullName)"
            }
            else {
                $failureCount++
                Write-Host "NULL     $aqn"
            }
        }

        Write-Host ""
        Write-Host "=== D) Instantiate extension types ==="
        foreach ($simpleName in $extensionTypeNames) {
            try {
                $t = $asm.GetType($simpleName, $true)
                $null = [Activator]::CreateInstance($t)
                Write-Host "NEW OK   $simpleName"
            }
            catch {
                $failureCount++
                Write-Host "NEW FAIL $simpleName"
                $ex = $_.Exception
                while ($ex) {
                    Write-Host "         $($ex.GetType().FullName): $($ex.Message)"
                    $ex = $ex.InnerException
                }
            }
        }
    }
}
finally {
    [AppDomain]::CurrentDomain.remove_AssemblyResolve($resolver)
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
    $lines = @(Get-Content -LiteralPath $latestLog.FullName)

    $indexes = @(for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match "Cannot load Third Party plug-in|Could not instantiate ITranslationProvider") {
            $i
        }
    })

    if ($indexes.Count -gt 0) {
        $firstIndex = $indexes[0]
        $start = [Math]::Max(0, $firstIndex - 25)
        $end = [Math]::Min($lines.Count - 1, $firstIndex + 12)
        Write-Host "--- First failure, lines $($start + 1)-$($end + 1) ---"
        for ($i = $start; $i -le $end; $i++) { Write-Host $lines[$i] }
    }
    else {
        Write-Host "No plug-in load errors found in latest log."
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

if ($failureCount -gt 0) {
    Write-Host ""
    Write-Host "Probe completed with $failureCount failure(s)."
    exit 1
}
