@echo off
setlocal EnableExtensions EnableDelayedExpansion

echo ============================================================
echo   Trados LLM Provider - Install / Clean Upgrade Helper
echo ============================================================
echo.

REM 1. Check if Trados Studio is running
tasklist /FI "IMAGENAME eq SDLTradosStudio.exe" 2>nul | find /I "SDLTradosStudio.exe" >nul
if "%ERRORLEVEL%"=="0" (
    echo [ERROR] RWS Trados Studio is currently running.
    echo Please close Trados Studio completely, then run this script again.
    echo.
    pause
    exit /b 1
)

set "PKG_NAME=TradosLlmProvider.sdlplugin"
set "TARGET_DIR=%APPDATA%\Trados\Trados Studio\18\Plugins\Packages"
set "TARGET_PKG=%TARGET_DIR%\%PKG_NAME%"
set "LOCAL_PKG=%~dp0%PKG_NAME%"
set "DOWNLOAD_URL=https://github.com/ismimberkay/trados-ai-api-plugin/releases/latest/download/TradosLlmProvider.sdlplugin"

echo Cleaning stale plugin packages and unpacked folders...
for %%D in (
    "%APPDATA%\Trados\Trados Studio\18\Plugins\Packages"
    "%LOCALAPPDATA%\Trados\Trados Studio\18\Plugins\Packages"
    "%APPDATA%\Trados\Trados Studio\Studio18\Plugins\Packages"
    "%LOCALAPPDATA%\Trados\Trados Studio\Studio18\Plugins\Packages"
) do (
    if exist "%%~D\%PKG_NAME%" (
        del /f /q "%%~D\%PKG_NAME%" >nul 2>&1
    )
)

for %%U in (
    "%APPDATA%\Trados\Trados Studio\18\Plugins\Unpacked"
    "%LOCALAPPDATA%\Trados\Trados Studio\18\Plugins\Unpacked"
    "%APPDATA%\Trados\Trados Studio\Studio18\Plugins\Unpacked"
    "%LOCALAPPDATA%\Trados\Trados Studio\Studio18\Plugins\Unpacked"
) do (
    if exist "%%~U\TradosLlmProvider" (
        rmdir /s /q "%%~U\TradosLlmProvider" >nul 2>&1
    )
    if exist "%%~U\Trados LLM Provider" (
        rmdir /s /q "%%~U\Trados LLM Provider" >nul 2>&1
    )
)

if defined ProgramData (
    for %%D in (
        "%ProgramData%\Trados\Trados Studio\18\Plugins\Packages"
        "%ProgramData%\Trados\Trados Studio\Studio18\Plugins\Packages"
    ) do (
        if exist "%%~D\%PKG_NAME%" (
            del /f /q "%%~D\%PKG_NAME%" >nul 2>&1
            if exist "%%~D\%PKG_NAME%" (
                echo [WARN] Skipped machine-wide path - run as Administrator to remove: "%%~D\%PKG_NAME%"
            )
        )
    )

    for %%U in (
        "%ProgramData%\Trados\Trados Studio\18\Plugins\Unpacked"
        "%ProgramData%\Trados\Trados Studio\Studio18\Plugins\Unpacked"
    ) do (
        if exist "%%~U\TradosLlmProvider" (
            rmdir /s /q "%%~U\TradosLlmProvider" >nul 2>&1
            if exist "%%~U\TradosLlmProvider" (
                echo [WARN] Skipped machine-wide path - run as Administrator to remove: "%%~U\TradosLlmProvider"
            )
        )
        if exist "%%~U\Trados LLM Provider" (
            rmdir /s /q "%%~U\Trados LLM Provider" >nul 2>&1
            if exist "%%~U\Trados LLM Provider" (
                echo [WARN] Skipped machine-wide path - run as Administrator to remove: "%%~U\Trados LLM Provider"
            )
        )
    )
)

if not exist "%TARGET_DIR%" (
    mkdir "%TARGET_DIR%"
    if errorlevel 1 (
        echo [ERROR] Could not create target directory: "%TARGET_DIR%"
        pause
        exit /b 1
    )
)

if exist "%LOCAL_PKG%" (
    echo Installing from local file: "%LOCAL_PKG%"
    copy /Y "%LOCAL_PKG%" "%TARGET_PKG%" >nul
    if errorlevel 1 (
        echo [ERROR] Failed to copy "%LOCAL_PKG%" to "%TARGET_PKG%".
        pause
        exit /b 1
    )
) else (
    echo Downloading latest release from GitHub...
    curl -fL -o "%TARGET_PKG%" "%DOWNLOAD_URL%"
    if errorlevel 1 (
        echo [ERROR] Download failed. Check your internet connection or download %PKG_NAME% manually.
        pause
        exit /b 1
    )
)

for %%F in ("%TARGET_PKG%") do set "PKG_SIZE=%%~zF"
if not defined PKG_SIZE set "PKG_SIZE=0"
if %PKG_SIZE% LEQ 0 (
    echo [ERROR] Installed package is empty or missing: "%TARGET_PKG%"
    pause
    exit /b 1
)

echo.
echo [OK] Installed successfully (%PKG_SIZE% bytes):
echo      %TARGET_PKG%
echo.
echo Saved API keys under %%LOCALAPPDATA%%\TradosLlmProvider were preserved.
echo.
echo NOTE: On first launch, Trados Studio will show an
echo       "Unsigned Trados Studio Plug-in Found" dialog.
echo       This is expected for GitHub releases - click Yes to load it.
echo.
pause
exit /b 0
