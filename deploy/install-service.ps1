# Run as Administrator
# Installs VersionControl.Agent as a Windows Service

param(
    [string]$ApiUrl     = "http://10.6.22.87:5186/",
    [string]$PublishDir = "$PSScriptRoot\agent-published",
    [switch]$SkipPublish
)


$exePath = Join-Path $PublishDir "versioncontrol.agent.exe"

# Publish only if requested and the exe doesn't already exist in PublishDir
if (-not $SkipPublish -and -not (Test-Path $exePath)) {
    Write-Host "Publishing Agent (dotnet publish)..."
    Push-Location "$PSScriptRoot\..\agent\versioncontrol.agent"
    dotnet publish -c Release -r win-x64 --self-contained -o $PublishDir
    Pop-Location
} else {
    Write-Host "Skipping publish (using existing $exePath)"
}


Write-Host "Installing Windows Service..."

# If service already exists, remove it so BinaryPathName / Recovery can be updated
$existing = Get-Service -Name "VersionControlAgent" -ErrorAction SilentlyContinue
if ($existing) {
    Write-Host "Existing service found. Removing it..."
    Stop-Service "VersionControlAgent" -ErrorAction SilentlyContinue
    sc.exe delete "VersionControlAgent" | Out-Null
    Start-Sleep -Seconds 2
}

New-Service `
    -Name       "VersionControlAgent" `
    -BinaryPathName $exePath `
    -DisplayName "VersionControl Agent" `
    -Description "Monitors running processes and enforces software version policies" `
    -StartupType Automatic

# Configure service Recovery: restart on failures.
# Settings: First/Second/Third failure -> Restart service (1 minute delay)
# This makes the agent much harder to “stop” by causing a crash.
sc.exe failure "VersionControlAgent" reset= 60 actions= restart/60000/restart/60000/restart/60000 | Out-Null

# Set Agent:ApiBaseUrl for the service
# В некоторых окружениях запись в Machine запрещена (нет прав/политики).
# Тогда вместо SetEnvironmentVariable используем файл конфигурации рядом с exe,
# чтобы агент прочитал ApiUrl из appsettings.json.

$appsettings = Join-Path $PublishDir "appsettings.json"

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

# Создаём/обновляем appsettings.json, если он не существует или отличается
($baseObj | ConvertTo-Json -Depth 10 -Compress) | Out-File -FilePath $appsettings -Encoding UTF8

Start-Service "VersionControlAgent"
Write-Host "Service started. Status:"
Get-Service "VersionControlAgent"
