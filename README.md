# Trados LLM Provider

An LLM-based Translation Provider plugin for RWS Trados Studio 2024 (v18) and later. Supports segment translation via DeepSeek, OpenAI, Anthropic (Claude), and custom OpenAI-compatible local endpoints (LM Studio, Ollama).

- **Target:** Trados Studio 18.0+ (tested on `18.1.4.6694`)
- **Framework:** .NET Framework 4.8 (classic non-SDK C# project)
- **Package:** Single `TradosLlmProvider.sdlplugin`
- **Status:** 74 unit tests passing; installed and verified in Trados Studio 2024

## Table of Contents

1. [Features](#features)
2. [Requirements](#requirements)
3. [Quick Start](#quick-start)
4. [Build & Packaging](#build--packaging)
5. [Installation & Removal](#installation--removal)
6. [Usage in Trados Studio](#usage-in-trados-studio)
7. [Providers & Defaults](#providers--defaults)
8. [Settings](#settings)
9. [Architecture](#architecture)
10. [Project Structure](#project-structure)
11. [Tests](#tests)
12. [Troubleshooting](#troubleshooting)
13. [Diagnostic Scripts](#diagnostic-scripts)
14. [Security & Privacy](#security--privacy)
15. [Known Limitations](#known-limitations)
16. [Versioning & Release](#versioning--release)
17. [License](#license)

## Features

| Area | Description |
| --- | --- |
| Multi-provider | DeepSeek, OpenAI (Responses API), Anthropic (Messages API), Custom OpenAI-compatible endpoints |
| Modern Settings UI | WPF (MVVM + `RelayCommand`) hosted inside WinForms `ElementHost`, with light/dark theme dictionaries |
| Secure Key Storage | Windows DPAPI (`ProtectedData`, `CurrentUser`), separate encrypted file per provider |
| Tag Preservation | Inline tags converted to `⟦TAG_0001⟧` placeholders, verified on response, retried once if corrupted |
| Context | Neighboring segments included in prompts during batch translation (configurable count) |
| Glossary | `source=target` term list; only terms matching the current segment are injected into the prompt |
| Caching | Thread-safe LRU cache keyed by source text, language pair, model, and prompt |
| Batch Mode | Sends tag-free segments as a numbered list in a single request (disabled by default) |
| Output Cleaning | Strips surrounding quotes, `Translation:` prefixes, and markdown code fences |
| Error Handling | No retries on 401/403; exponential backoff with `Retry-After` on 429 and 5xx |
| Zero External JSON Deps | Uses `System.Web.Script.Serialization.JavaScriptSerializer` to avoid `Newtonsoft.Json` conflicts with Studio |

## Requirements

- Windows
- RWS Trados Studio 2024 (`Studio18`) installed
- Visual Studio 2022 or later with the **.NET desktop development** workload
- .NET SDK (for `dotnet test` only)
- Strong-name key `TradosLlmProvider\TradosLlmProvider.snk` (included in repository)

### Environment Variable

SDK references are resolved via `TRADOS_STUDIO18_DIR` instead of hardcoded paths:

```powershell
[Environment]::SetEnvironmentVariable(
    "TRADOS_STUDIO18_DIR",
    "C:\Program Files (x86)\Trados\Trados Studio\Studio18",
    "User")
```

Open a new PowerShell window after setting the variable. If unset or missing `Sdl.Core.PluginFramework.dll`, the build stops with a clear error in `ValidateTradosStudioDir`.

## Quick Start

```powershell
cd trados-ai-api-plugin
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Configuration Debug -RunTests -CleanInstall
```

This command rebuilds the solution, runs all 74 tests, packages `.sdlplugin`, validates the manifest, removes old installations, and installs the package into Trados Studio (Studio must be closed).

Expected output:

```text
Created package: ...\bin\Debug\TradosLlmProvider.sdlplugin
Verified PluginPackage manifest: Trados LLM Provider v1.1.0.0
Installed package to: ...\Trados\Trados Studio\18\Plugins\Packages\TradosLlmProvider.sdlplugin
```

## Build & Packaging

> **Important:** WPF XAML cannot be compiled with `dotnet build`. Use full .NET Framework MSBuild from a Visual Studio Developer PowerShell:

```powershell
msbuild TradosLlmProvider.sln /restore /t:Rebuild /p:Configuration=Debug
dotnet test .\TradosLlmProvider.Tests\TradosLlmProvider.Tests.csproj --no-build --configuration Debug
```

### `BuildPlugin.ps1` Parameters

| Parameter | Effect |
| --- | --- |
| `-Configuration Debug\|Release` | Build configuration (default: `Debug`) |
| `-RunTests` | Runs tests with `--no-build` after compilation |
| `-Install` | Copies package to Studio's Plugins folder (Studio must be closed) |
| `-CleanInstall` | Removes previous package and unpacked folders before installing |
| `-Uninstall` | Removes package and unpacked folders; preserves API keys |

### Package Contents

```text
pluginpackage.manifest.xml
TradosLlmProvider.dll
TradosLlmProvider.plugin.xml
TradosLlmProvider.plugin.resources
```

RWS SDK DLLs are not bundled (`<Private>False</Private>`); Studio loads its own assemblies.

## Installation & Removal

### Paths

```text
Package:  %APPDATA%\Trados\Trados Studio\18\Plugins\Packages\TradosLlmProvider.sdlplugin
Unpacked: %APPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider
API Keys: %LOCALAPPDATA%\TradosLlmProvider\*.dpapi
```

### Manual Installation

Double-click the `.sdlplugin` file to use the RWS AppStore Integration installer, or copy it directly into the `Packages` folder while Studio is closed.

> **Unsigned Plug-in Prompt on Startup:** Because this `.sdlplugin` is distributed outside the RWS AppStore, Trados Studio will display an **"Unsigned Trados Studio Plug-in Found"** warning dialog when starting up. This is expected—click **Yes** to load the plug-in.

### Uninstall

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Uninstall
```

API keys are preserved by default. To remove them completely, delete `%LOCALAPPDATA%\TradosLlmProvider`.

## Usage in Trados Studio

1. Open Trados Studio and verify **Trados LLM Provider** is enabled under **File > Options > Plug-ins**.
2. Open or create a project.
3. Go to **Project Settings > Language Pairs > All Language Pairs > Translation Memory and Automated Translation**.
4. Click **Use > Trados LLM Provider**.
5. Choose a provider, enter your API key, verify with **Test Connection**, and save.
6. Translate segments in the Editor or run **Batch Tasks > Pre-translate Files**.

## Providers & Defaults

| Provider | Endpoint | Default Model | API Key | Notes |
| --- | --- | --- | --- | --- |
| DeepSeek | `https://api.deepseek.com/chat/completions` | `deepseek-flash` | Required | OpenAI-compatible Chat Completions; optional disable-thinking toggle |
| OpenAI | `https://api.openai.com/v1/responses` | `gpt-6.2-astra` | Required | Responses API (`instructions`, `input`, `max_output_tokens`, `store=false`) |
| Claude | `https://api.anthropic.com/v1/messages` | `claude-sonnet-5-5` | Required | `x-api-key` + `anthropic-version`; separate `system` field |
| Custom (OpenAI-compatible) | `http://localhost:1234/v1/chat/completions` | `local-model` | Optional | LM Studio / Ollama; allows `http://` and empty key |

Suggested models are dropdown presets only; the model field accepts any custom model ID. Hosted providers require HTTPS.

## Settings

The settings dialog is organized into six sections:

- **Provider:** Switches between the four providers and loads the corresponding endpoint, defaults, and saved key.
- **API Key:** Masked input with show/hide toggle (optional for Custom).
- **Connection:** Editable model dropdown and base URL with inline validation.
- **Parameters:** Temperature (0–2), Max Tokens, timeout (seconds), and DeepSeek thinking-mode toggle.
- **Prompt Template:** Free-text template requiring `{text}`. Supported variables: `{sourceLang}`, `{targetLang}`, `{text}`, `{context}`, `{glossary}`.
- **Quality:** Glossary (`source=target` per line), context segment count (0–10), in-memory cache toggle, and batch mode/size (2–50).

Provider settings are persisted through Studio's provider state using per-provider URIs (`tradosllm://deepseek`, `tradosllm://openai`, `tradosllm://anthropic`, `tradosllm://custom`). API keys are never written to URIs or Studio state.

## Architecture

```text
Studio
  └─ LlmTranslationProviderFactory          (ITranslationProviderFactory)
       └─ LlmTranslationProvider            (ITranslationProvider)
            └─ LlmTranslationProviderLanguageDirection
                 └─ TranslationPipeline
                      ├─ TagPlaceholderCodec        Tag encoding/restoration
                      ├─ GlossaryFormatter          Term filtering
                      ├─ ContextFormatter           Neighboring segment context
                      ├─ TranslationMemoryCache     Thread-safe LRU cache
                      ├─ TagRetryCoordinator        Single retry on broken tags
                      ├─ BatchTranslationCodec      Numbered list / JSON batching
                      ├─ TranslationOutputCleaner   Response cleanup
                      └─ IChatTranslationClient
                           ├─ DeepSeekChatTranslationClient
                           ├─ OpenAiResponsesTranslationClient
                           ├─ AnthropicMessagesTranslationClient
                           └─ OpenAiCompatibleChatCompletionsClient

  └─ LlmTranslationProviderWinFormsUI       (ITranslationProviderWinFormsUI)
       └─ SettingsWindow (WinForms Form)
            └─ ElementHost
                 └─ SettingsView (WPF UserControl)
                      └─ SettingsViewModel
```

All HTTP clients share `JsonChatTranslationClientBase` with TLS 1.2+, configurable timeout, `CancellationToken` support, immediate failure on permanent errors (400/401/402/403/404), and exponential backoff with `Retry-After` on 429/5xx.

## Project Structure

```text
TradosLlmProvider/
  Clients/          Provider clients and error descriptions
  Configuration/    Provider enum, settings model, DPAPI store, validator
  DeepSeek/         IChatTranslationClient and DeepSeek client
  Provider/         Trados ITranslationProvider implementation
  Quality/          Glossary, context, tags, batching, pipeline, cache
  UI/               WinForms host, WPF SettingsView, ViewModel, themes
TradosLlmProvider.Tests/   74 xUnit tests (net48, offline)
docs/                      Compatibility and release checklist
BuildPlugin.ps1            Build, test, package, install, uninstall
```

## Tests

74 offline xUnit tests using `RecordingHttpMessageHandler` (no live network calls):

```powershell
msbuild TradosLlmProvider.sln /restore /t:Rebuild /p:Configuration=Debug
dotnet test .\TradosLlmProvider.Tests\TradosLlmProvider.Tests.csproj --no-build --configuration Debug
```

## Troubleshooting

- **Plugin appears in Plug-ins list but not in Translation Providers:** Usually caused by an unsigned assembly or mismatched `PublicKeyToken` in `plugin.xml`. `BuildPlugin.ps1` enforces strong-name signing with `TradosLlmProvider.snk` and rewrites the token automatically.
- **`MSB4019: Microsoft.WinFX.targets was not found`:** Use Visual Studio `msbuild` instead of `dotnet build`.
- **PowerShell script execution disabled:** Run with `-ExecutionPolicy Bypass` as shown in Quick Start.
- **Studio logs:** Check `%APPDATA%\Trados\Trados Studio\Studio18\logs\` for `TradosLlmProvider` or `PluginFrameworkException`.

## Diagnostic Scripts

Read-only scripts (run with Studio closed):

| Script | Purpose |
| --- | --- |
| `DiagnosePlugin.ps1` | Checks package/unpacked folders, contents, assembly identity, and log matches |
| `CompareExtensions.ps1` | Compares `plugin.xml` side by side with installed reference plugins |
| `ProbePluginLoad.ps1` | Inspects DLL assembly references and exported types |
| `ProbeTypeResolution.ps1` | Simulates Studio type resolution |
| `CollectPluginEvidence.ps1` | Exports diagnostic bundle to `_diag` |

## Security & Privacy

- Segment text is sent to the selected third-party API endpoint.
- API keys are encrypted via Windows DPAPI (`CurrentUser` scope) under `%LOCALAPPDATA%\TradosLlmProvider` and are never logged or stored in Studio state.
- For confidential projects, use the **Custom** provider with a local LLM server (LM Studio / Ollama) so no text leaves your machine.

## Known Limitations

- Context is only available in batch translation (`SearchSegments`); single-segment lookups (`SearchSegment`) do not expose neighboring segments.
- Light/dark theme detection follows the Windows `AppsUseLightTheme` setting.
- Caching is disabled in batch mode.
- `temperature` is omitted for OpenAI and Anthropic requests to avoid incompatibilities with reasoning models.

## Versioning & Release

Uses `MAJOR.MINOR.PATCH.BUILD` kept synchronized across `AssemblyVersion`, `AssemblyFileVersion`, `plugin.xml`, and `pluginpackage.manifest.xml` (verified by `PackagingAndCompatibilityTests`). Manifest sets `minversion="18.0"` with no `maxversion`. See [`docs/compatibility-and-release.md`](docs/compatibility-and-release.md) for the release checklist.

## License

MIT — see [LICENSE](LICENSE).
