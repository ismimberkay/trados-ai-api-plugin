# Trados LLM Provider

An LLM-based Translation Provider plugin for RWS Trados Studio (`18.0+`). Supports segment translation via DeepSeek, OpenAI, Anthropic (Claude), and custom OpenAI-compatible local endpoints (LM Studio, Ollama).

> **Direct Download (`.sdlplugin`):** [**Download Latest Release (v1.1.0)**](https://github.com/ismimberkay/trados-ai-api-plugin/releases/latest)
>
> **Easy 1-Click Install for Beginners (Windows Command Prompt / CMD):**
> Close Trados Studio, open **Command Prompt (`cmd`)**, paste the command below, and press Enter (no extra packages or Visual Studio required—it downloads the latest `.sdlplugin`, clears any old cache, and installs it automatically):
>
> ```cmd
> mkdir "%APPDATA%\Trados\Trados Studio\18\Plugins\Packages" 2>nul & rmdir /s /q "%APPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider" 2>nul & curl -L -o "%APPDATA%\Trados\Trados Studio\18\Plugins\Packages\TradosLlmProvider.sdlplugin" "https://github.com/ismimberkay/trados-ai-api-plugin/releases/latest/download/TradosLlmProvider.sdlplugin"
> ```
>
> Then open Trados Studio and click **Yes** if it shows the *"Unsigned Trados Studio Plug-in Found"* prompt.

- **Compatibility:** Tested on Trados Studio 2024 (`18.1.4.6694`), but not limited to 2024—the manifest targets `18.0+` with no upper version cap so it should work on other compatible versions as well. If you run into an issue on another Studio version, please [open an issue](https://github.com/ismimberkay/trados-ai-api-plugin/issues) with your version number and it will be fixed promptly.
- **Framework:** .NET Framework 4.8 (classic non-SDK C# project, zero external runtime dependencies)
- **Package:** Single `TradosLlmProvider.sdlplugin`
- **Status:** 106 unit tests passing; installed and verified in Trados Studio 2024

## Table of Contents

1. [Screenshots & Speed](#screenshots--speed)
2. [Features](#features)
3. [Requirements](#requirements)
4. [Quick Start](#quick-start)
5. [Build & Packaging](#build--packaging)
6. [Installation & Removal](#installation--removal)
7. [Usage in Trados Studio](#usage-in-trados-studio)
8. [Providers & Defaults](#providers--defaults)
9. [Settings](#settings)
10. [Architecture](#architecture)
11. [Project Structure](#project-structure)
12. [Tests](#tests)
13. [Troubleshooting](#troubleshooting)
14. [Diagnostic Scripts](#diagnostic-scripts)
15. [Security & Privacy](#security--privacy)
16. [Known Limitations](#known-limitations)
17. [Versioning & Release](#versioning--release)
18. [License](#license)

## Screenshots & Speed

Once a segment is clicked or activated, the plugin translates as quickly as the selected AI provider responds (actual latency depends on current API traffic/load and the chosen model). In our test environment, **DeepSeek Flash 1214** (`deepseek-flash`) consistently returned segment translations in **under 1 second**.

### Live Translation in Trados Studio Editor
![Live translation example in Trados Studio Editor](Samples/ceviri%20ornegi.jpeg)

### Editor Home Ribbon (`LLM: ON` / `LLM: OFF` & `Re-translate`)
| LLM: ON | LLM: OFF |
| --- | --- |
| ![Editor Home Ribbon LLM ON](Samples/home%20buton%20llm%20on.jpeg) | ![Editor Home Ribbon LLM OFF](Samples/home%20buton%20kapali.jpeg) |

### Settings UI (3-Tab Layout & Profile Comparison)
![Settings Connection Tab](Samples/settings%20default%20page.jpeg)

![Language and Prompt Profiles](Samples/setting%20profiles.jpeg)

### Distinguishable Provider Profiles in Project Settings
![Translation Providers in Project Settings](Samples/translation%20plugins%20settings.jpeg)

## Features

| Area | Description |
| --- | --- |
| Multi-provider | DeepSeek, OpenAI (Responses API), Anthropic (Messages API), Custom OpenAI-compatible endpoints |
| 3-Tab Settings UI & TR/EN | WPF (MVVM + `RelayCommand`) organized into **Connection**, **Language & Prompt**, and **Quality** tabs with Dark/Light theme styling and instant Turkish/English UI switching |
| Language Overrides & Display Names | Optional Source/Target language overrides (`Auto` default + `⇄ Swap`) and distinguishable provider display names in Trados Studio (e.g., `Trados LLM Provider (DeepSeek - Technical, -> ZH)`) |
| Style Presets & Live Profile Tester | 4 style presets (**Formal**, **Technical**, **Academic**, **Localization**), zero-cost static examples, live **Test Active** / **Compare 4 Profiles** tester, and fast API-only **Test Connection** |
| Editor Ribbon Controls | Always-English large **LLM: ON / OFF** toggle (zero API calls when OFF) and **Re-translate** button (one-shot cache bypass) on the Editor **Home** tab with Keyboard Shortcuts support |
| Secure Key Storage | Windows DPAPI (`ProtectedData`, `CurrentUser`), separate encrypted file per provider |
| Tag Preservation | Inline tags converted to `⟦TAG_0001⟧` placeholders, verified on response, retried once if corrupted |
| Context | Neighboring segments included in prompts during batch translation (configurable count) |
| Glossary & File Import | `source=target` term list plus `.csv`/`.tsv`/`.txt` import with deduplication; only terms matching the current segment are injected |
| Caching | Thread-safe LRU cache keyed by source text, language pair, model, and prompt (skips blank responses; supports one-shot bypass) |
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

This command rebuilds the solution, runs all 106 tests, packages `.sdlplugin`, validates the manifest, removes old installations, and installs the package into Trados Studio (Studio must be closed).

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
| `-Install` | Removes stale `Unpacked` folders and copies the new package to Studio's `Packages` folder (Studio must be closed) |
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

### Direct Download & Manual Installation

Download `TradosLlmProvider.sdlplugin` from the [Latest GitHub Release](https://github.com/ismimberkay/trados-ai-api-plugin/releases/latest), close Trados Studio 18, and double-click the `.sdlplugin` file to use the RWS AppStore Integration installer—or copy it directly into the `Packages` folder while Studio is closed.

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

### Editor Home Ribbon Controls

When a document is open in the Editor, the **LLM Provider** group on the **Home** tab provides two large controls (always in English, assignable under **File > Options > Keyboard Shortcuts**):

- **LLM: ON / OFF:** Pauses or resumes LLM lookups immediately without mutating Project Settings. While **OFF**, single and batch lookups return empty results with zero API calls and no cache side effects.
- **Re-translate:** Arms a one-shot cache bypass and triggers a fresh translation lookup on the active segment via Trados Studio's native active-segment lookup, updating the cache with the new result. Automatically disabled while **LLM: OFF**.

## Providers & Defaults

| Provider | Endpoint | Default Model | API Key | Notes |
| --- | --- | --- | --- | --- |
| DeepSeek | `https://api.deepseek.com/chat/completions` | `deepseek-flash` | Required | OpenAI-compatible Chat Completions; optional disable-thinking toggle |
| OpenAI | `https://api.openai.com/v1/responses` | `gpt-6.2-astra` | Required | Responses API (`instructions`, `input`, `max_output_tokens`, `store=false`) |
| Claude | `https://api.anthropic.com/v1/messages` | `claude-sonnet-5-5` | Required | `x-api-key` + `anthropic-version`; separate `system` field |
| Custom (OpenAI-compatible) | `http://localhost:1234/v1/chat/completions` | `local-model` | Optional | LM Studio / Ollama; allows `http://` and empty key |

Suggested models are dropdown presets only; the model field accepts any custom model ID. Hosted providers require HTTPS.

## Settings

The settings dialog uses a **3-tab layout** with Dark/Light theme styling, a top-right **TR / EN** UI language toggle, and a fixed bottom bar for **Test Connection** (fast API-only connectivity/auth/model check), live validation summary, **Cancel**, and **Save**:

- **Connection tab:**
  - **Provider:** Switches between the four providers and loads defaults and per-provider encrypted API keys.
  - **API Key & Connection:** Masked key input with show/hide toggle (optional for Custom), editable model dropdown, and base URL with inline validation.
  - **Parameters:** Temperature (0–2), Max Tokens, timeout (seconds), and DeepSeek thinking-mode toggle.
- **Language & Prompt tab:**
  - **Translation Languages:** Optional editable **Source Language** and **Target Language** overrides (defaulting to `Auto` / Trados project language) with a one-click **⇄ Swap** button.
  - **Prompt Template & Presets:** Free-text template requiring `{text}` (`{sourceLang}`, `{targetLang}`, `{text}`, `{context}`, `{glossary}`) plus 5 presets (**General / Balanced**, **Formal & Corporate**, **Technical**, **Academic**, **Localization / Natural**). Active preset and language overrides are reflected in Trados Studio's provider display name (e.g., `Trados LLM Provider (DeepSeek - Technical, -> ZH)`).
  - **Profile Examples & Live Profile Test:** Built-in zero-cost static examples across the 4 distinct style profiles plus an interactive box to run **Test Active** (1 live call) or **Compare 4 Profiles** (sequential 4-profile comparison).
- **Quality tab:**
  - **Glossary:** `source=target` term list with **Import File...** supporting `.csv`, `.tsv`, and `.txt` (UTF-8 with/without BOM, quoted CSV fields, `=`, `\t`, `,`, `;` delimiters) and deduplicating merge.
  - **Context, Cache & Batch:** Context segment count (0–10), in-memory cache toggle, and batch mode/size (2–50).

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
                 └─ SettingsView (WPF UserControl, 3 tabs + TR/EN UiLocalization)
                      └─ SettingsViewModel

  └─ LlmEditorRibbonGroup                   (AbstractRibbonGroup, Editor Home tab)
       ├─ ToggleLlmTranslationAction        (LLM: ON / OFF via PluginRuntimeState)
       └─ RetranslateActiveSegmentAction    (One-shot cache bypass + active lookup)
```

All HTTP clients share `JsonChatTranslationClientBase` with TLS 1.2+, configurable timeout, `CancellationToken` support, immediate failure on permanent errors (400/401/402/403/404), and exponential backoff with `Retry-After` on 429/5xx.

## Project Structure

```text
TradosLlmProvider/
  Clients/          Provider clients and TR/EN error descriptions
  Configuration/    Provider enum, settings model, LanguageCatalog, PluginRuntimeState, DPAPI store, validator
  DeepSeek/         IChatTranslationClient and DeepSeek client
  Provider/         Trados ITranslationProvider implementation
  Quality/          Glossary, GlossaryFileParser, PromptPresets, context, tags, batching, pipeline, cache
  UI/               WinForms host, WPF SettingsView, ViewModel, UiLocalization, LlmEditorRibbonActions, RibbonIconFactory, themes
TradosLlmProvider.Tests/   106 xUnit tests (net48, offline; includes LanguageAndLocalizationTests & PromptPresetsAndGlossaryImportTests)
docs/                      Compatibility and release checklist
BuildPlugin.ps1            Build, test, package, install, uninstall
```

## Tests

106 offline xUnit tests using `RecordingHttpMessageHandler` and fake clients (no live network calls):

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
