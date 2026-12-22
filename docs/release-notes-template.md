# Trados LLM Provider vX.Y.Z

> **Release Type:** `Latest` / `Pre-release` *(use `vX.Y.Z-rc.1` or `vX.Y.Z-beta.1` and mark as Pre-release for intermediate or major-refactor builds before promoting to Latest)*

## What's Changed

- ...

## Installation & Upgrade

1. Close **Trados Studio**.
2. Download **`TradosLlmProvider.sdlplugin`** and **`InstallOrUpdate.cmd`** from the assets below into the same folder, then double-click `InstallOrUpdate.cmd` (automatically cleans stale `Unpacked` folders across `%APPDATA%` and `%LOCALAPPDATA%` and preserves saved DPAPI API keys).
3. Or copy `TradosLlmProvider.sdlplugin` manually to `%APPDATA%\Trados\Trados Studio\18\Plugins\Packages\` after deleting any existing `TradosLlmProvider` / `Trados LLM Provider` folders under `%APPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\` and `%LOCALAPPDATA%\Trados\Trados Studio\18\Plugins\Unpacked\`.

> **Expected First-Launch Warning:** The plugin assembly is strong-name signed (`TradosLlmProvider.snk`), but the `.sdlplugin` package is not RWS AppStore-signed. When Trados Studio shows *"Unsigned Trados Studio Plug-in Found"*, click **Yes** to load it.

## Compatibility

- **Tested on:** Trados Studio 2024 (`18.1.4.6694`)
- **Manifest range:** `TradosStudio >= 18.0` (`.NET Framework 4.8`, no upper cap; other Studio 18+ versions are expected to work but untested)
