# ============================================================================
# Установка VersionControl.Agent как Windows-службы
# Служба: VersionControlAgent, автозапуск при старте ПК (StartupType Automatic)
#
# Запуск (от имени администратора):
#   powershell -ExecutionPolicy Bypass -File deploy\install-service.ps1
#
# Параметры:
#   -ExePath    путь к versioncontrol.agent.exe
#               (по умолчанию: deploy\agent-published\versioncontrol.agent.exe)
#   -ApiUrl     адрес API (по умолчанию: http://10.6.22.87:5186/)
#   -Workshop   цех агента (по умолчанию: 7)
#   -ScriptPath путь к ps1-скрипту синхронизации ТПО
#   -SkipPublish не пересобирать агент, если exe уже существует
# ============================================================================

param(
    [string]$ApiUrl     = "http://10.6.22.87:5186/",
    [string]$ExePath    = "$PSScriptRoot\agent-published\versioncontrol.agent.exe",
    [string]$Workshop   = "7",
    [string]$ScriptPath = "C:\techsoft\ТПО\batnik\batnikcheck_folders.ps1",
    [switch]$SkipPublish
)

$ErrorActionPreference = "Stop"
$ServiceName = "VersionControlAgent"

# ── Проверка прав администратора ─────────────────────────────────────────
$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

if (-not $isAdmin) {
    Write-Host "Ошибка: скрипт нужно запускать от имени администратора." -ForegroundColor Red
    exit 1
}

# ── Сборка агента, если exe отсутствует ──────────────────────────────────
if (-not (Test-Path $ExePath)) {
    if ($SkipPublish) {
        Write-Host "Ошибка: exe не найден: $ExePath" -ForegroundColor Red
        exit 1
    }

    $csproj = Join-Path $PSScriptRoot "..\agent\versioncontrol.agent\versioncontrol.agent.csproj"
    if (-not (Test-Path $csproj)) {
        Write-Host "Ошибка: исходники не найдены ($csproj). Укажите -ExePath на собранный exe." -ForegroundColor Red
        exit 1
    }

    $publishDir = Split-Path $ExePath -Parent
    New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

    Write-Host "Сборка агента (dotnet publish)..."
    Push-Location (Split-Path $csproj -Parent)
    dotnet publish -c Release -r win-x64 --self-contained -o $publishDir
    Pop-Location

    if (-not (Test-Path $ExePath)) {
        Write-Host "Ошибка: сборка не дала exe: $ExePath" -ForegroundColor Red
        exit 1
    }
}

$fullExePath = (Resolve-Path $ExePath).Path

# ── Удаление старой службы (если есть) ───────────────────────────────────
$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existing) {
    Write-Host "Обнаружена существующая служба $ServiceName — останавливаю и удаляю..."
    Stop-Service $ServiceName -Force -ErrorAction SilentlyContinue
    sc.exe delete $ServiceName | Out-Null
    Start-Sleep -Seconds 2
}

# ── Регистрация службы: автозапуск при старте ПК ────────────────────────
# Кавычки вокруг пути обязательны, если путь содержит пробелы.
$binaryPath = '"{0}"' -f $fullExePath

New-Service `
    -Name $ServiceName `
    -BinaryPathName $binaryPath `
    -DisplayName "VersionControl Agent" `
    -Description "Мониторинг версий ТПО и выполнение задач синхронизации" `
    -StartupType Automatic

# ── Восстановление после сбоев (рестарт вместо остановки) ───────────────
sc.exe failure $ServiceName reset= 60 actions= restart/60000/restart/60000/restart/60000 | Out-Null

# ── Конфигурация через переменные окружения (exe однофайловый) ──────────
# Двойное подчёркивание = разделитель ":" в ключах конфигурации.
[Environment]::SetEnvironmentVariable("Api__BaseUrl", $ApiUrl, "Machine")
[Environment]::SetEnvironmentVariable("Tpo__Workshop", $Workshop, "Machine")
[Environment]::SetEnvironmentVariable("Tpo__ScriptPath", $ScriptPath, "Machine")
[Environment]::SetEnvironmentVariable("Tpo__TimeoutMinutes", "30", "Machine")

# ── Запуск и проверка ────────────────────────────────────────────────────
Start-Service $ServiceName
Start-Sleep -Seconds 2

$svc = Get-Service $ServiceName
Write-Host ""
Write-Host "Служба установлена: $ServiceName"
Write-Host "Статус: $($svc.Status)"
Write-Host "Тип запуска: $($svc.StartType) (автозапуск при старте ПК)"
Write-Host "Exe: $fullExePath"
Write-Host "API: $ApiUrl"
Write-Host "Цех: $Workshop"
Write-Host "Скрипт: $ScriptPath"

if ($svc.Status -ne "Running") {
    Write-Host ""
    Write-Host "ВНИМАНИЕ: служба не запустилась. Смотрите журнал:" -ForegroundColor Yellow
    Write-Host "  Get-EventLog -LogName Application -Source VersionControlAgent -Newest 20" -ForegroundColor Yellow
    exit 1
}
