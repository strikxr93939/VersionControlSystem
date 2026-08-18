# Run as Administrator
# Installs VersionControl.Agent as a Windows Service

param(
    [string]$ApiUrl     = "http://localhost:5186/",
    [string]$PublishDir = "$PSScriptRoot\agent-published"
)

Write-Host "Publishing Agent..."
Push-Location "$PSScriptRoot\..\agent\versioncontrol.agent"
dotnet publish -c Release -r win-x64 --self-contained -o $PublishDir
Pop-Location

$exePath = Join-Path $PublishDir "versioncontrol.agent.exe"

Write-Host "Installing Windows Service..."
New-Service `
    -Name       "VersionControlAgent" `
    -BinaryPathName $exePath `
    -DisplayName "VersionControl Agent" `
    -Description "Monitors running processes and enforces software version policies" `
    -StartupType Automatic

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
