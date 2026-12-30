# Trados LLM Provider

[![Version: v1.3.0](https://img.shields.io/badge/Version-v1.3.0-2563EB?style=flat-square)](https://github.com/ismimberkay/trados-ai-api-plugin/releases/latest)
[![Trados Studio](https://img.shields.io/badge/Trados%20Studio-18.0%2B-0078D4?style=flat-square)](#compatibility)
[![Tests](https://img.shields.io/badge/tests-345%2B%20passing-16A34A?style=flat-square)](#tests)
[![License: MIT](https://img.shields.io/badge/License-MIT-475569?style=flat-square)](#license)

<p align="center">
  <a href="https://berkaymanci.cloud/"><img src="https://img.shields.io/badge/WEB-berkaymanci.cloud-0F172A?style=for-the-badge&labelColor=1E293B" alt="berkaymanci.cloud" /></a>
  <a href="mailto:contact@berkaymanci.cloud"><img src="https://img.shields.io/badge/MAIL-contact%40berkaymanci.cloud-2563EB?style=for-the-badge&labelColor=1E293B" alt="contact@berkaymanci.cloud" /></a>
</p>

**Bring fast, low-cost LLMs like DeepSeek—plus Claude, OpenAI, or 100% offline local models (Ollama / LM Studio)—directly into RWS Trados Studio.**

Most AI plugins lock you into monthly subscriptions or pricey OpenAI API tiers. **Trados LLM Provider** is a free, open-source **BYOK (Bring Your Own Key)** translation provider built for real-world translation volume: sub-second segment responses, inline tag protection, glossary injection, style presets, and zero middleman servers.

> **Direct Download:** [Download Latest Release (`TradosLlmProvider.sdlplugin` — v1.3.0)](https://github.com/ismimberkay/trados-ai-api-plugin/releases/latest)

![Trados LLM Provider live demo in Trados Studio](Samples/demo.gif)

---

## Quick Navigation

**For Translators:** [Install (1-Click or Manual)](#installation) · [Screenshots & Speed](#screenshots--speed) · [Usage in Trados Studio](#usage-in-trados-studio) · [Features](#features) · [Providers & Defaults](#providers--defaults) · [Settings](#settings) · [Security & Privacy](#security--privacy)

**For Developers:** [Build from Source](#building-from-source) · [Architecture & Project Structure](#architecture--project-structure) · [Tests](#tests) · [Troubleshooting & Diagnostics](#troubleshooting--diagnostic-scripts) · [Versioning & License](#versioning--release)

---

## Why This Plugin?

* **Built for cost-efficient volume:** Use high-accuracy, low-cost models like **DeepSeek** (`deepseek-flash` consistently returns segments in **under 1 second** in testing) instead of paying steep OpenAI token bills.
* **Privacy on your terms:** API keys are encrypted locally with Windows DPAPI (never stored in Studio project files or sent to any third-party proxy). For strict NDA projects, switch to **Custom** with **Ollama / LM Studio** so no text leaves your machine.
* **Made for daily CAT workflows:** Inline tag preservation (`⟦TAG_0001⟧`), glossary `.csv/.tsv/.txt` import, one-click `LLM: ON / OFF` and `Re-translate` Editor ribbon buttons, and 5 prompt style presets with a live 4-profile comparison tester.

---

## Installation

### Option 1: Easy Clean Install / Upgrade (`InstallOrUpdate.cmd`)

1. Close **Trados Studio**.
2. Download **`InstallOrUpdate.cmd`** (and optionally `TradosLlmProvider.sdlplugin` into the same folder) from the [Latest GitHub Release](https://github.com/ismimberkay/trados-ai-api-plugin/releases/latest) and double-click `InstallOrUpdate.cmd`.
   *(Verifies Studio is closed, clears stale `Packages`/`Unpacked` folders under `%APPDATA%` and `%LOCALAPPDATA%`, installs the latest `.sdlplugin`, and preserves saved DPAPI API keys.)*

Or run the equivalent one-liner in **Command Prompt (`cmd`)** while Trados Studio is closed:

```cmd
mkdir "%APPDATA%\Trados\Trados Studio\18\Plugins\Packages" 2>nul & rmdir /s /q "%APPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider" 2>nul & rmdir /s /q "%APPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\Trados LLM Provider" 2>nul & rmdir /s /q "%LOCALAPPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider" 2>nul & rmdir /s /q "%LOCALAPPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\Trados LLM Provider" 2>nul & curl -fL -o "%APPDATA%\Trados\Trados Studio\18\Plugins\Packages\TradosLlmProvider.sdlplugin" "https://github.com/ismimberkay/trados-ai-api-plugin/releases/latest/download/TradosLlmProvider.sdlplugin"
```

### Option 2: Manual Download

1. Download `TradosLlmProvider.sdlplugin` from the [Latest GitHub Release](https://github.com/ismimberkay/trados-ai-api-plugin/releases/latest).
2. Close **Trados Studio**.
3. If you are upgrading from an earlier version, delete any existing unpacked folders under `%APPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider` and `%LOCALAPPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider` (and any `Trados LLM Provider` folder in those directories) so Studio unpacks the new release cleanly.
4. Double-click the `.sdlplugin` file to install via the RWS AppStore Integration installer—or copy it manually into:
   ```text
   %APPDATA%\Trados\Trados Studio\18\Plugins\Packages\
   ```

> **First-Launch Prompt ("Unsigned Plug-in"):** The compiled assembly is strong-name signed (`TradosLlmProvider.snk`), but because the `.sdlplugin` package is distributed directly via GitHub rather than the RWS AppStore, the package itself is not RWS AppStore-signed. Trados Studio will show an *"Unsigned Trados Studio Plug-in Found"* dialog on startup—this is expected; click **Yes** to load it.

### Compatibility

* **Trados Studio:** Not exclusive to Trados Studio 2024. Currently **tested and verified only on Trados Studio 2024 (`18.1.4.6694`)**; the manifest sets `minversion="18.0"` with no upper version cap, so it should work on other Trados Studio versions sharing the same Studio 18 / `.NET Framework 4.8` plugin architecture (untested). If you encounter an issue on another version, please [open an issue](https://github.com/ismimberkay/trados-ai-api-plugin/issues) with your Studio build number.
* **Runtime:** `.NET Framework 4.8`, single `.sdlplugin` package, **zero external runtime dependencies** (no `Newtonsoft.Json` conflicts).

---

## Screenshots & Speed

Once a segment is clicked or activated, the plugin translates as fast as the selected AI provider responds (actual latency depends on model and current API traffic). In our test environment, **DeepSeek Flash 1214 (`deepseek-flash`)** consistently returned segment translations in **under 1 second**.

### Live Translation in Trados Studio Editor
![Live translation example in Trados Studio Editor](Samples/ceviri%20ornegi.jpeg)

### Editor Home Ribbon (`LLM: ON` / `LLM: OFF` & `Re-translate`)
| LLM: ON | LLM: OFF |
| --- | --- |
| ![Editor Home Ribbon LLM ON](Samples/home%20buton%20llm%20on.jpeg) | ![Editor Home Ribbon LLM OFF](Samples/home%20buton%20kapali.jpeg) |

### Settings UI (3-Tab Layout & Live 4-Profile Comparison)
![Settings Connection Tab](Samples/settings%20default%20page.jpeg)

![Language and Prompt Profiles](Samples/setting%20profiles.jpeg)

### Distinguishable Provider Profiles in Project Settings
![Translation Providers in Project Settings](Samples/translation%20plugins%20settings.jpeg)

---

## Usage in Trados Studio

1. Open Trados Studio and verify **Trados LLM Provider** is enabled under **File → Options → Plug-ins**.
2. Open or create a project.
3. Go to **Project Settings → Language Pairs → All Language Pairs → Translation Memory and Automated Translation**.
4. Click **Use… → Trados LLM Provider**.
5. Choose a provider (e.g., **DeepSeek**), enter your API key, verify with **Test Connection**, and click **Save**.
6. Translate segments in the Editor or run **Batch Tasks → Pre-translate Files**.

### Editor Home Ribbon Controls

When a document is open in the Editor, the **LLM Provider** group on the **Home** tab provides two large controls (assignable under **File → Options → Keyboard Shortcuts**; the toggle badge stays concise as `LLM: ON` / `LLM: OFF`, while the re-translate label (`Re-translate` / `Yeniden Çevir`) and ribbon tooltips dynamically follow the active TR/EN UI language):

* **`LLM: ON` / `LLM: OFF`:** Pauses or resumes LLM lookups instantly without changing Project Settings. While `OFF`, single and batch lookups return empty results with **zero API calls** and no cache side effects.
* **`Re-translate`:** Arms a one-shot cache bypass and triggers a fresh translation on the active segment via Studio's native lookup, updating the cache with the new result. Automatically disabled while `LLM: OFF`.

---

## Features

| Area | Capability |
| :--- | :--- |
| **Multi-Provider** | DeepSeek, OpenAI (Responses API), Anthropic Claude (Messages API), and Custom OpenAI-compatible local or remote endpoints (LM Studio, Ollama, etc.). |
| **3-Tab Settings UI & TR/EN** | Modern WPF UI (MVVM + `RelayCommand`) organized into *Connection*, *Language & Prompt*, and *Quality* tabs with Dark/Light theme styling and instant Turkish/English switching. |
| **Language Overrides & Display Names** | Optional Source/Target language overrides (`Auto` default + `⇄ Swap`) and distinguishable display names in Studio (e.g., `Trados LLM Provider (DeepSeek - Technical, -> ZH)`). |
| **Style Presets & Live Profile Tester** | 5 presets (*General / Balanced*, *Formal & Corporate*, *Technical*, *Academic*, *Localization / Natural*), zero-cost static examples, live **Test Active** / **Compare 4 Profiles**, and fast API-only **Test Connection**. |
| **Editor Ribbon Controls** | Large `LLM: ON / OFF` toggle (zero API calls when OFF) and `Re-translate` button (one-shot cache bypass) on the Editor Home tab with full keyboard shortcut support. |
| **Tag Preservation** | Converts inline tags to `⟦TAG_0001⟧` placeholders, verifies integrity on response, and automatically retries once if any tag is corrupted. |
| **Glossary & File Import** | `source=target` term list plus `.csv` / `.tsv` / `.txt` import with deduplication; only terms matching the active segment are injected to save tokens. |
| **Context Window** | Includes neighboring segments in prompts during batch translation (configurable `0–10`). |
| **Caching & Batch Mode** | Thread-safe LRU cache keyed by source text, language pair, model, and prompt (skips blank responses; supports one-shot bypass). Optional batch mode sends tag-free segments as a JSON array (`["..."]`) expecting a JSON object (`{"translations":["..."]}`) response (off by default). |
| **Output Cleaning & Resilience** | Strips stray quotes, `Translation:` prefixes, and markdown code fences. No retries on `400/401/402/403/404`; exponential backoff with `Retry-After` on `429` and `5xx`. |
| **Security & Zero Conflicts** | Windows DPAPI (`CurrentUser`) encrypted per-provider key storage. Uses built-in `JavaScriptSerializer` to avoid `Newtonsoft.Json` conflicts with Studio. |

---

## Providers & Defaults

| Provider | Endpoint | Default Model | API Key | Notes |
| :--- | :--- | :--- | :--- | :--- |
| **DeepSeek** | `https://api.deepseek.com/chat/completions` | `deepseek-flash` | Required | OpenAI-compatible Chat Completions; optional disable-thinking toggle |
| **OpenAI** | `https://api.openai.com/v1/responses` | `gpt-6.2-astra` | Required | Responses API (`instructions`, `input`, `max_output_tokens`, `store=false`) |
| **Claude** | `https://api.anthropic.com/v1/messages` | `claude-sonnet-5-5` | Required | `x-api-key` + `anthropic-version`; separate `system` field |
| **Custom (Local / OpenAI-compatible)** | `http://localhost:1234/v1/chat/completions` | `local-model` | Optional | LM Studio / Ollama; allows `http://` only for loopback (`localhost` / `127.0.0.1` / `[::1]`) and empty key |

> Suggested models are dropdown presets only—the model field accepts any custom model ID. Hosted providers and remote custom endpoints enforce HTTPS (TLS 1.2+); `Custom` allows `http://` only for loopback addresses (`localhost`, `127.0.0.1`, `[::1]`). `Custom` endpoints loaded from `.sdlproj` files also require local origin approval (recorded automatically when saved in the Settings UI).

---

## Settings

The settings dialog uses a **3-tab layout** with Dark/Light theme styling, a top-right **TR / EN** UI language toggle, and a fixed bottom bar for **Test Connection** (fast API-only connectivity/auth/model check), live validation summary, **Cancel**, and **Save**:

* **Connection tab:** Switch providers (auto-loads defaults and per-provider encrypted API key), masked key input with show/hide toggle, editable model dropdown, base URL with inline validation, Temperature (`0–2`), Max Tokens, timeout (seconds), and DeepSeek thinking-mode toggle.
* **Language & Prompt tab:** Optional Source/Target language overrides (`Auto` + `⇄ Swap`), customizable prompt template requiring `{text}` (supports `{sourceLang}`, `{targetLang}`, `{text}`, `{context}`, `{glossary}`), 5 style presets, built-in zero-cost static examples across the 4 style profiles, and live **Test Active** (1 call) / **Compare 4 Profiles** (sequential 4-profile test).
* **Quality tab:** Glossary editor with **Import File…** (`.csv`, `.tsv`, `.txt`; UTF-8 with/without BOM; quoted CSV fields; `=`, `\t`, `,`, `;` delimiters; deduplicating merge), context segment count (`0–10`), in-memory cache toggle, and batch mode/size (`2–50`).

Provider settings are persisted in Studio using per-provider URIs (`tradosllm://deepseek`, `tradosllm://openai`, `tradosllm://anthropic`, `tradosllm://custom`). **API keys are never written to URIs or Studio state.**

---

## Security & Privacy

* Segment text is sent directly from your machine to your selected API endpoint—there is no intermediary server.
* API keys are encrypted via **Windows DPAPI (`ProtectedData`, `CurrentUser` scope)** under `%LOCALAPPDATA%\TradosLlmProvider\*.dpapi` and are never logged or stored in Studio project settings.
* **Custom endpoint origin approval:** `Custom` endpoints loaded from `.sdlproj` files require local origin approval before sending segments. Saving a Custom endpoint in the Settings UI automatically records its approved origin in a DPAPI-protected `%LOCALAPPDATA%\TradosLlmProvider\custom-<origin-hash>-trusted.dpapi` marker so untrusted project files cannot silently exfiltrate segments to unapproved endpoints.
* For confidential/NDA projects, select **Custom** and point to a local server (**LM Studio** or **Ollama**) so no text leaves your machine.
* **No telemetry or automatic update checks:** The plugin makes no background network requests; new releases are checked and installed manually via [GitHub Releases](https://github.com/ismimberkay/trados-ai-api-plugin/releases/latest) or `InstallOrUpdate.cmd`.

### Uninstall & File Paths

```text
Package:          %APPDATA%\Trados\Trados Studio\18\Plugins\Packages\TradosLlmProvider.sdlplugin
Unpacked (Roam):  %APPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider
Unpacked (Local): %LOCALAPPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\TradosLlmProvider
API Keys:         %LOCALAPPDATA%\TradosLlmProvider\*.dpapi
```

To uninstall, close Trados Studio and either delete the `Package` and `Unpacked` paths above or run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Uninstall
```

API keys are preserved by default. To remove them completely, delete `%LOCALAPPDATA%\TradosLlmProvider` and clear any saved provider credentials in Trados Studio's credential store (or remove the provider entry in Project Settings before uninstalling).

### Known Limitations

* Context segments are only available during batch translation (`SearchSegments`); single-segment lookups (`SearchSegment`) do not expose neighboring segments.
* Light/dark theme detection follows the Windows `AppsUseLightTheme` setting.
* `temperature` is omitted for OpenAI and Anthropic requests to avoid incompatibilities with reasoning models.

---

## Building from Source

*(For developers and contributors—end users only need the `.sdlplugin` release above.)*

### Requirements

* Windows + RWS Trados Studio (`Studio18` / `18.0+`, tested on 2024) installed
* Visual Studio 2022 or later with the **.NET desktop development** workload
* .NET SDK (for `dotnet test` only)
* Strong-name key `TradosLlmProvider\TradosLlmProvider.snk` (included in repository)

### Environment Variable

SDK references resolve via `TRADOS_STUDIO18_DIR`, overriding the default `C:\Program Files (x86)\Trados\Trados Studio\Studio18` fallback when Trados Studio is installed elsewhere:

```powershell
[Environment]::SetEnvironmentVariable(
    "TRADOS_STUDIO18_DIR",
    "C:\Program Files (x86)\Trados\Trados Studio\Studio18",
    "User")
```

Open a new PowerShell window after setting the variable. If `TRADOS_STUDIO18_DIR` is unset, the build falls back to `C:\Program Files (x86)\Trados\Trados Studio\Studio18`; if `Sdl.Core.PluginFramework.dll` is missing from the resolved directory, the build stops with a clear error in `ValidateTradosStudioDir`.

### Quick Build & Install

```powershell
cd trados-ai-api-plugin
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\BuildPlugin.ps1 -Configuration Debug -RunTests -CleanInstall
```

This rebuilds the solution, packages `.sdlplugin`, validates the manifest, runs all **345+ unit tests**, removes stale installations, and installs into Trados Studio *(Studio must be closed)*.

Expected output:

```text
Created package: ...\bin\Debug\TradosLlmProvider.sdlplugin
Verified PluginPackage manifest: Trados LLM Provider v1.3.0.0
Installed package to: ...\Trados\Trados Studio\18\Plugins\Packages\TradosLlmProvider.sdlplugin
```

<details>
<summary><strong>Manual MSBuild Commands, Script Parameters & Package Contents</strong></summary>

> **Important:** WPF XAML cannot be compiled with `dotnet build`. Use `.\BuildPlugin.ps1 -Configuration Debug -RunTests` for the full build, `.sdlplugin` packaging, and test run. If you run full .NET Framework `msbuild` + `dotnet test` manually from a Visual Studio Developer PowerShell on a clean clone, run `.\BuildPlugin.ps1 -Configuration Debug` at least once first so `TradosLlmProvider.sdlplugin` exists for packaging verification tests:

```powershell
.\BuildPlugin.ps1 -Configuration Debug
msbuild TradosLlmProvider.sln /restore /t:Rebuild /p:Configuration=Debug
dotnet test .\TradosLlmProvider.Tests\TradosLlmProvider.Tests.csproj --no-build --configuration Debug
```

#### `BuildPlugin.ps1` Parameters

| Parameter | Effect |
| :--- | :--- |
| `-Configuration Debug\|Release` | Build configuration (default: `Debug`) |
| `-RunTests` | Runs tests with `--no-build` after packaging `.sdlplugin` |
| `-Install` | Removes stale `Unpacked` folders and copies the package to Studio's `Packages` folder (Studio must be closed) |
| `-CleanInstall` | Removes previous package and unpacked folders before installing |
| `-Uninstall` | Removes package and unpacked folders; preserves API keys |

#### Package Contents

```text
pluginpackage.manifest.xml
TradosLlmProvider.dll
TradosLlmProvider.plugin.xml
TradosLlmProvider.plugin.resources
```

RWS SDK DLLs are not bundled (`<Private>False</Private>`); Studio loads its own assemblies.

</details>

---

## Architecture & Project Structure

<details>
<summary><strong>View Architecture Diagram & Folder Layout</strong></summary>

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
                      ├─ BatchTranslationCodec      JSON array / JSON object batching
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

All four concrete clients (`DeepSeekChatTranslationClient`, `OpenAiResponsesTranslationClient`, `AnthropicMessagesTranslationClient`, and `OpenAiCompatibleChatCompletionsClient`) inherit from `JsonChatTranslationClientBase` and share retry, timeout, bounded-response, TLS 1.2+, `CancellationToken`, error-sanitization, immediate failure on permanent errors (`400/401/402/403/404`), and exponential backoff with `Retry-After` on `429/5xx` behavior.

```text
TradosLlmProvider/
  Clients/          Provider clients and TR/EN error descriptions
  Configuration/    Provider enum, settings model, LanguageCatalog, PluginRuntimeState, DPAPI store, validator
  DeepSeek/         IChatTranslationClient and DeepSeek client
  Provider/         Trados ITranslationProvider implementation
  Quality/          Glossary, GlossaryFileParser, PromptPresets, context, tags, batching, pipeline, cache
  UI/               WinForms host, WPF SettingsView, ViewModel, UiLocalization, LlmEditorRibbonActions, RibbonIconFactory, themes
TradosLlmProvider.Tests/   345+ xUnit tests (net48, offline; includes LanguageAndLocalizationTests, PromptPresetsAndGlossaryImportTests, ProviderSecurityTests, ProviderExtendedTests, HostUiAndEdgeCaseTests, UiLifecycleAndCoverageTests)
docs/                      Compatibility and release checklist
BuildPlugin.ps1            Build, test, package, install, uninstall
```

</details>

---

## Tests

345+ offline xUnit tests using `RecordingHttpMessageHandler` and fake clients (no live network calls):

```powershell
.\BuildPlugin.ps1 -Configuration Debug -RunTests
```

---

## Troubleshooting & Diagnostic Scripts

* **Plugin appears in Plug-ins list but not in Translation Providers:** Usually caused by a missing strong-name assembly signature or mismatched `PublicKeyToken` in `plugin.xml`. `BuildPlugin.ps1` enforces strong-name signing of `TradosLlmProvider.dll` with `TradosLlmProvider.snk` and rewrites the token automatically (note: strong-name signing is separate from RWS AppStore `.sdlplugin` package signing, so Studio still shows the expected *"Unsigned Trados Studio Plug-in Found"* prompt on first launch).
* **`MSB4019: Microsoft.WinFX.targets was not found`:** Use Visual Studio `msbuild` instead of `dotnet build`.
* **PowerShell script execution disabled:** Run with `-ExecutionPolicy Bypass` as shown in Quick Build & Install.
* **Studio logs:** Check `%APPDATA%\Trados\Trados Studio\18\` / `%LOCALAPPDATA%\Trados\Trados Studio\18\` (and `%APPDATA%\Trados\Trados Studio\Studio18\logs\`) for `TradosLlmProvider` or `PluginFrameworkException`, or run `.\tools\DiagnosePlugin.ps1`.

<details>
<summary><strong>Diagnostic Scripts (run with Studio closed; evidence collection writes to a timestamped _diag folder)</strong></summary>

| Script | Purpose |
| :--- | :--- |
| `tools/DiagnosePlugin.ps1` | Checks package/unpacked folders, contents, assembly identity, and log matches |
| `tools/CompareExtensions.ps1` | Compares `plugin.xml` side by side with installed reference plugins |
| `tools/ProbePluginLoad.ps1` | Inspects DLL assembly references and exported types |
| `tools/ProbeTypeResolution.ps1` | Simulates Studio type resolution |
| `tools/CollectPluginEvidence.ps1` | Exports diagnostic bundle to `_diag/` in the repository root (ignored by git) |

</details>

---

## Versioning & Release

Uses `MAJOR.MINOR.PATCH.BUILD` kept synchronized across `AssemblyVersion`, `AssemblyFileVersion`, `plugin.xml`, and `pluginpackage.manifest.xml` (verified by `PackagingAndCompatibilityTests`). Manifest sets `minversion="18.0"` with no `maxversion`. See [`docs/compatibility-and-release.md`](docs/compatibility-and-release.md) for the release checklist.

## License

MIT — see [LICENSE](LICENSE).
