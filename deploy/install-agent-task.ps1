# Installs VersionControl.Agent as a scheduled task (runs on PC startup)
# Target exe path (on target machine):
#   C:\techsoft\agent-published\VersionControl.Agent.exe
#
# Optionally publishes agent locally into PublishDir if exe is missing.
# Also writes Api:BaseUrl into appsettings.json next to the exe.

param(
    [string]$ApiUrl = "http://10.6.22.87:5186/",
    [string]$PublishDir = "C:\techsoft\agent-published",
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"

$taskName = "VersionControlAgent"
$exePath = Join-Path $PublishDir "VersionControl.Agent.exe"
$appsettings = Join-Path $PublishDir "appsettings.json"

# Publish only if requested and the exe doesn't already exist in PublishDir
if (-not $SkipPublish -and -not (Test-Path $exePath)) {
    Write-Host "Publishing Agent (dotnet publish) into $PublishDir ..."
    $agentCsprojDir = Join-Path $PSScriptRoot "..\agent\versioncontrol.agent"

    if (-not (Test-Path $agentCsprojDir)) {
        throw "Agent dir not found: $agentCsprojDir"
    }

    New-Item -ItemType Directory -Force -Path $PublishDir | Out-Null
    Push-Location $agentCsprojDir
    dotnet publish -c Release -r win-x64 --self-contained -o $PublishDir
    Pop-Location
} else {
    Write-Host "Skipping publish (using existing $exePath)"
}

if (-not (Test-Path $exePath)) {
    throw "Agent exe not found: $exePath"
}

# Ensure appsettings.json with Api:BaseUrl
$baseObj = @{
    "Logging" = @{
        "LogLevel" = @{
            "Default" = "Information"
        }
    }
    "Api" = @{
        "BaseUrl" = $ApiUrl
    }
}

($baseObj | ConvertTo-Json -Depth 10 -Compress) | Out-File -FilePath $appsettings -Encoding UTF8

Write-Host "Installing scheduled task '$taskName' ..."

# Create action: run agent exe
$action = New-ScheduledTaskAction -Execute $exePath -WorkingDirectory $PublishDir

# Trigger: At system startup
$trigger = New-ScheduledTaskTrigger -AtStartup

# Settings: don't stop on power transitions; allow start when available
$settings = New-ScheduledTaskSettingsSet `
    -StartWhenAvailable `
    -DontStopIfGoingOnBatteries `
    -AllowStartIfOnBatteries `
    -MultipleInstances IgnoreNew

# Run as SYSTEM with highest privileges
$principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest

# If exists, unregister first to ensure update works reliably
if (Get-ScheduledTask -TaskName $taskName -ErrorAction SilentlyContinue) {
    Unregister-ScheduledTask -TaskName $taskName -Confirm:$false -ErrorAction SilentlyContinue | Out-Null
}

Register-ScheduledTask `
    -TaskName $taskName `
    -Action $action `
    -Trigger $trigger `
    -Principal $principal `
    -Settings $settings | Out-Null

Write-Host "Scheduled task installed."
Write-Host "Task status:"
Get-ScheduledTask -TaskName $taskName | Select-Object TaskName, State

