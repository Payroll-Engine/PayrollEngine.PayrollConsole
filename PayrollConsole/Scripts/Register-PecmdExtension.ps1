# Register-PecmdExtension.ps1
# Registers the file extensions of the Payroll Engine Console for the current user (no admin required):
#   .pecmd   command file, opened with the console
#   .lexpkg  lex package, opened with: LexInstall "<file>" /wait
#   .mcppkg  server package, opened with: McpInstall "<file>" /wait
# Usage: .\Register-PecmdExtension.ps1 [-ConsolePath <path>] [-Unregister]

param(
    [string] $ConsolePath = "",
    [switch] $Unregister
)

$ErrorActionPreference = "Stop"
$regRoot  = "HKCU:\Software\Classes"
$fileExts = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts"

# --- file types: extension, ProgId, description, content type, command line of the open verb ({0} = console path) ---
$fileTypes = @(
    @{ Extension = ".pecmd";  ProgId = "pecmdfile";
       Description = "Payroll Engine Command File";
       ContentType = "application/x-pecmd";
       OpenCommand = '"{0}" "%1"' },
    @{ Extension = ".lexpkg"; ProgId = "lexpkgfile";
       Description = "Payroll Engine Lex Package";
       ContentType = "application/x-payrollengine-lexpkg";
       OpenCommand = '"{0}" LexInstall "%1" /wait' },
    @{ Extension = ".mcppkg"; ProgId = "mcppkgfile";
       Description = "Payroll Engine Server Package";
       ContentType = "application/x-payrollengine-mcppkg";
       OpenCommand = '"{0}" McpInstall "%1" /wait' }
)

if ($Unregister) {
    foreach ($type in $fileTypes) {
        Write-Host "Removing $($type.Extension) registration..."
        Remove-Item -Path "$regRoot\$($type.ProgId)" -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -Path "$regRoot\$($type.Extension)" -Recurse -Force -ErrorAction SilentlyContinue
        $fileExtsBase = "$fileExts\$($type.Extension)"
        Remove-Item -Path "$fileExtsBase\UserChoice"      -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -Path "$fileExtsBase\OpenWithProgids" -Recurse -Force -ErrorAction SilentlyContinue
        Remove-Item -Path "$fileExtsBase\OpenWithList"    -Recurse -Force -ErrorAction SilentlyContinue
    }
    Write-Host "Done."
    exit 0
}

# --- Resolve PayrollConsole path ---
if (-not $ConsolePath) {
    $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
    $exeName   = "PayrollEngine.PayrollConsole.exe"

    # 1. Next to this script (correct when run from the published Bin\Console\ folder)
    $candidates = @(
        (Join-Path $scriptDir $exeName),
        # 2. One level up (when run from Scripts\ subfolder in the source repo)
        (Join-Path (Split-Path -Parent $scriptDir) $exeName)
    )

    $ConsolePath = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1

    if (-not $ConsolePath) {
        # 3. Try PATH
        $found = Get-Command $exeName -ErrorAction SilentlyContinue
        if ($found) { $ConsolePath = $found.Source }
    }

    if (-not $ConsolePath) {
        Write-Error (
            "PayrollEngine.PayrollConsole.exe not found.`n" +
            "Run this script from the published Bin\Console\ folder, " +
            "or pass -ConsolePath to specify the location."
        )
    }
}

$ConsolePath = (Resolve-Path $ConsolePath).Path
Write-Host "Using PayrollConsole: $ConsolePath"

# --- Register in HKCU (no admin needed) ---
foreach ($type in $fileTypes) {
    $extension = $type.Extension
    $progId    = $type.ProgId
    $extKey    = "$regRoot\$extension"
    $typeKey   = "$regRoot\$progId"
    $openKey   = "$typeKey\shell\open\command"

    Write-Host "Registering $extension..."

    New-Item -Path $extKey -Force | Out-Null
    Set-ItemProperty -Path $extKey -Name "(Default)" -Value $progId
    Set-ItemProperty -Path $extKey -Name "Content Type" -Value $type.ContentType

    New-Item -Path $typeKey -Force | Out-Null
    Set-ItemProperty -Path $typeKey -Name "(Default)" -Value $type.Description

    New-Item -Path "$typeKey\DefaultIcon" -Force | Out-Null
    Set-ItemProperty -Path "$typeKey\DefaultIcon" -Name "(Default)" -Value "`"$ConsolePath`",0"

    New-Item -Path $openKey -Force | Out-Null
    Set-ItemProperty -Path $openKey -Name "(Default)" -Value ($type.OpenCommand -f $ConsolePath)

    # --- Clean up OpenWithProgids: remove all stale ProgID entries except the own one ---
    $openWithProgidsKey = "$fileExts\$extension\OpenWithProgids"
    if (Test-Path $openWithProgidsKey) {
        Write-Host "Cleaning up OpenWithProgids of $extension..."
        $stale = (Get-Item $openWithProgidsKey).GetValueNames() | Where-Object { $_ -ne $progId }
        foreach ($name in $stale) {
            Remove-ItemProperty -Path $openWithProgidsKey -Name $name -Force -ErrorAction SilentlyContinue
            Write-Host "  Removed stale entry: '$name'"
        }
    } else {
        New-Item -Path $openWithProgidsKey -Force | Out-Null
    }
    Set-ItemProperty -Path $openWithProgidsKey -Name $progId -Value ([byte[]]@()) -Type Binary

    # --- Set UserChoice to the ProgId (highest priority, prevents Open With dialog) ---
    $userChoiceKey = "$fileExts\$extension\UserChoice"
    New-Item -Path $userChoiceKey -Force | Out-Null
    Set-ItemProperty -Path $userChoiceKey -Name 'ProgId' -Value $progId
    Write-Host "UserChoice of $extension set to '$progId'."
}

Write-Host "Registration complete."
Write-Host "  .pecmd files open with PayrollConsole."
Write-Host "  .lexpkg files are installed with PayrollConsole (LexInstall)."
Write-Host "  .mcppkg files are installed with PayrollConsole (McpInstall)."
Write-Host "To undo: .\Register-PecmdExtension.ps1 -Unregister"
