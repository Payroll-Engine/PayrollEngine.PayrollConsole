#!/bin/bash

# ============================================================
# Pack.sh -- PayrollEngine.PayrollConsole (macOS/Linux)
# Deploys the console into the folder PayrollEngineConsoleDir
# (MSBuild target DeployConsole, hooked on dotnet pack).
# Usage: ./Pack.sh [ConsoleDir]
#   ConsoleDir  overrides the environment variable PayrollEngineConsoleDir
# Stop a running console of that folder first: it locks the assemblies.
# ============================================================

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

if [ -n "$1" ]; then
    export PayrollEngineConsoleDir="$1"
fi
if [ -z "$PayrollEngineConsoleDir" ]; then
    echo "Usage: ./Pack.sh [ConsoleDir]"
    echo "Set the environment variable PayrollEngineConsoleDir or pass the console folder."
    exit 1
fi

echo ""
echo "=== Pack PayrollConsole to $PayrollEngineConsoleDir ==="
echo ""

dotnet pack "$SCRIPT_DIR/PayrollConsole/PayrollEngine.PayrollConsole.csproj" --configuration Release
if [ $? -ne 0 ]; then
    echo ""
    echo "=== PACK FAILED ==="
    exit 1
fi

echo ""
echo "=== COMPLETED SUCCESSFULLY ==="
