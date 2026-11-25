@echo off
setlocal

:: ============================================================
:: Pack.cmd -- PayrollEngine.PayrollConsole (Windows)
:: Deploys the console into the folder PayrollEngineConsoleDir
:: (MSBuild target DeployConsole, hooked on dotnet pack).
:: Usage: Pack.cmd [ConsoleDir]
::   ConsoleDir  overrides the environment variable PayrollEngineConsoleDir
:: Stop a running console of that folder first: it locks the assemblies.
:: ============================================================

if not "%~1"=="" set "PayrollEngineConsoleDir=%~1"
if "%PayrollEngineConsoleDir%"=="" goto help

echo.
echo === Pack PayrollConsole to %PayrollEngineConsoleDir% ===
echo.

dotnet pack "%~dp0PayrollConsole\PayrollEngine.PayrollConsole.csproj" --configuration Release
if errorlevel 1 (
    echo.
    echo === PACK FAILED ===
    exit /b 1
)

echo.
echo === COMPLETED SUCCESSFULLY ===
exit /b 0

:help
echo Usage: Pack.cmd [ConsoleDir]
echo Set the environment variable PayrollEngineConsoleDir or pass the console folder.
exit /b 1
