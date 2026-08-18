<#
.SYNOPSIS
Синхронизация программ с сервера: копирование новых версий, создание ярлыков
.DESCRIPTION
Версия с поддержкой цеховой структуры:
- ЦЕХ ЗАДАЕТСЯ ВРУЧНУЮ В НАЧАЛЕ СКРИПТА
- КОПИРУЮТСЯ: Общие программы + программы только УКАЗАННОГО ЦЕХА
- Действующие ТПО: цех определяется по папке-родителю (Ceh, Ceh_25, Ceh_19 и т.д.)
- Тестовые ТПО: цех определяется по наличию "ЦЕХ N" в названии папки
- Программы чужих цехов перемещаются в папку ТПО
- Устаревшие версии программ удаляются
- Программы-сироты (нет на сервере) перемещаются в ТПО
- Автоматическое обновление версий программ
.AUTHOR
Евдокимов В.А.(ОАСУП)
.VERSION
0.14.0
#>

# ============================================================================
# ПРИВЕТСТВИЕ
# ============================================================================
Write-Host "`n" -NoNewline
Write-Host "===========================================================" -ForegroundColor Cyan
Write-Host "  СИНХРОНИЗАЦИЯ ПРОГРАММ С СЕРВЕРА" -ForegroundColor Cyan
Write-Host "===========================================================" -ForegroundColor Cyan
Write-Host "Дата: $(Get-Date)" -ForegroundColor Yellow
Write-Host "Пользователь: $env:USERNAME" -ForegroundColor Yellow
Write-Host "Компьютер: $env:COMPUTERNAME" -ForegroundColor Yellow
Write-Host "===========================================================" -ForegroundColor Cyan
Write-Host ""

# ============================================================================
# РУЧНАЯ НАСТРОЙКА ЦЕХА
# ============================================================================
# ⚠️ ВАЖНО: УКАЖИТЕ НОМЕР ЦЕХА ВРУЧНУЮ!
# Варианты: "7", "19", "25", "5", "LPI"
# ============================================================================

$CURRENT_WORKSHOP = "25"

# ============================================================================
# НАСТРОЙКИ
# ============================================================================

# Пути на сервере
$SOURCE_PROD = @(
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto\Ceh",                                           # общие программы
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto\Ceh_$CURRENT_WORKSHOP"                         # программы текущего цеха
)

# Все папки цехов на сервере
$WORKSHOP_FOLDERS = @(
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto\Ceh",
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto\Ceh_5",
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto\Ceh_7",
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto\Ceh_19",
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto\Ceh_20",
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto\Ceh_23",
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto\Ceh_25",
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Действующие ТПО\auto\LPI"
)

$SOURCE_TEST = @(
    "\\10.6.0.55\Technology_Soft\Scan_Soft\Тестовые ТПО\Тестовые_ТПО"
)

# Локальные пути
$BASE_DIR = "C:\testsofft"
$PROD_DIR = "C:\testsofft\Действующие ТПО"
$TEST_DIR = "C:\testsofft\Тестовые ТПО"
$OTHER_DIR = "C:\testsofft\ТПО"
$LOG = "$PSScriptRoot\sync.log"

$script:copiedPrograms = @{}

# ============================================================================
# ФУНКЦИИ
# ============================================================================

function Write-Log {
    param(
        [string]$Message,
        [string]$Color = "White"
    )
    $timestamp = Get-Date -Format "yyyy-MM-dd HH:mm:ss"
    $logMsg = "$timestamp - $Message"
    try {
        Add-Content -Path $LOG -Value $logMsg -ErrorAction Stop
    } catch {}
    Write-Host $logMsg -ForegroundColor $Color
}

# Таблица соответствия латиница -> кириллица
$LatinToCyrillic = @{
    'a' = 'а'; 'b' = 'б'; 'c' = 'ц'; 'd' = 'д'; 'e' = 'е'; 'f' = 'ф'; 'g' = 'г'
    'h' = 'х'; 'i' = 'и'; 'j' = 'й'; 'k' = 'к'; 'l' = 'л'; 'm' = 'м'; 'n' = 'н'
    'o' = 'о'; 'p' = 'п'; 'q' = 'к'; 'r' = 'р'; 's' = 'с'; 't' = 'т'; 'u' = 'у'
    'v' = 'в'; 'w' = 'в'; 'x' = 'кс'; 'y' = 'ы'; 'z' = 'з'
    'A' = 'А'; 'B' = 'Б'; 'C' = 'Ц'; 'D' = 'Д'; 'E' = 'Е'; 'F' = 'Ф'; 'G' = 'Г'
    'H' = 'Х'; 'I' = 'И'; 'J' = 'Й'; 'K' = 'К'; 'L' = 'Л'; 'M' = 'М'; 'N' = 'Н'
    'O' = 'О'; 'P' = 'П'; 'Q' = 'К'; 'R' = 'Р'; 'S' = 'С'; 'T' = 'Т'; 'U' = 'У'
    'V' = 'В'; 'W' = 'В'; 'X' = 'КС'; 'Y' = 'Ы'; 'Z' = 'З'
}

# Таблица соответствия кириллица -> латиница
$CyrillicToLatin = @{
    'а' = 'a'; 'б' = 'b'; 'в' = 'v'; 'г' = 'g'; 'д' = 'd'; 'е' = 'e'; 'ё' = 'e'
    'ж' = 'zh'; 'з' = 'z'; 'и' = 'i'; 'й' = 'y'; 'к' = 'k'; 'л' = 'l'; 'м' = 'm'
    'н' = 'n'; 'о' = 'o'; 'п' = 'p'; 'р' = 'r'; 'с' = 's'; 'т' = 't'; 'у' = 'u'
    'ф' = 'f'; 'х' = 'h'; 'ц' = 'c'; 'ч' = 'ch'; 'ш' = 'sh'; 'щ' = 'sch'; 'ъ' = ''
    'ы' = 'y'; 'ь' = ''; 'э' = 'e'; 'ю' = 'yu'; 'я' = 'ya'
    'А' = 'A'; 'Б' = 'B'; 'В' = 'V'; 'Г' = 'G'; 'Д' = 'D'; 'Е' = 'E'; 'Ё' = 'E'
    'Ж' = 'Zh'; 'З' = 'Z'; 'И' = 'I'; 'Й' = 'Y'; 'К' = 'K'; 'Л' = 'L'; 'М' = 'M'
    'Н' = 'N'; 'О' = 'O'; 'П' = 'P'; 'Р' = 'R'; 'С' = 'S'; 'Т' = 'T'; 'У' = 'U'
    'Ф' = 'F'; 'Х' = 'H'; 'Ц' = 'C'; 'Ч' = 'Ch'; 'Ш' = 'Sh'; 'Щ' = 'Sch'; 'Ъ' = ''
    'Ы' = 'Y'; 'Ь' = ''; 'Э' = 'E'; 'Ю' = 'Yu'; 'Я' = 'Ya'
}

function Convert-ToCyrillic {
    param([string]$Text)
    
    $result = $Text
    foreach ($latin in $LatinToCyrillic.Keys) {
        $result = $result -replace [regex]::Escape($latin), $LatinToCyrillic[$latin]
    }
    return $result
}

function Convert-ToLatin {
    param([string]$Text)
    
    $result = $Text
    foreach ($cyrillic in $CyrillicToLatin.Keys) {
        $result = $result -replace [regex]::Escape($cyrillic), $CyrillicToLatin[$cyrillic]
    }
    return $result
}

function Normalize-Name {
    param([string]$Name)
    
    if ([string]::IsNullOrWhiteSpace($Name)) {
        return ""
    }
    
    # Сохраняем оригинал для обработки
    $normalized = $Name
    
    # 1. Приводим в нижний регистр
    $normalized = $normalized.ToLower()
    
    # 2. Заменяем все возможные варианты написания (и латиницу, и кириллицу) на единый вид
    # Сначала заменяем латиницу на кириллицу для единообразия
    $normalized = Convert-ToCyrillic -Text $normalized
    
    # Но также проверяем и обратный вариант - если имя в латинице, оно уже должно быть преобразовано
    
    # 3. Удаляем версии и даты
    $normalized = $normalized -replace '[vV]\.?\s*[\d\.]+', ''
    $normalized = $normalized -replace '\d+\.\d+[\.\d]*', ''
    $normalized = $normalized -replace 'от\s*\d+', ''
    $normalized = $normalized -replace '\d{8}', ''
    $normalized = $normalized -replace '\d{2}\.\d{2}\.\d{2,4}', ''
    
    # 4. Удаляем номера в скобках
    $normalized = $normalized -replace '\s*\(\d+\)\s*', ' '
    
    # 5. Удаляем лишние пробелы и точки в конце
    $normalized = $normalized -replace '\s+\.', '.'
    $normalized = $normalized -replace '\s+', ' '
    $normalized = $normalized -replace '\.$', ''
    $normalized = $normalized.Trim()
    
    # 6. Удаляем предлоги
    $normalized = $normalized -replace '\s+(от|с|до|из|по|на|за|под|над|перед|для|без)\s+', ' '
    
    # 7. Удаляем слово "цех" с номером для сравнения (но сохраняем в отдельной переменной если нужно)
    $normalized = $normalized -replace 'цех\s*\d+', ''
    $normalized = $normalized -replace 'цеха\s*\d+', ''
    
    # 8. Заменяем распространенные варианты написания
    $commonReplacements = @{
        'сборка' = 'sborka'
        'sborka' = 'сборка'
        'наладка' = 'naladka'
        'naladka' = 'наладка'
        'пуск' = 'pusk'
        'pusk' = 'пуск'
        'настройка' = 'nastroyka'
        'nastroyka' = 'настройка'
        'тест' = 'test'
        'test' = 'тест'
        'программа' = 'programma'
        'programma' = 'программа'
        'софт' = 'soft'
        'soft' = 'софт'
        'утилита' = 'utilita'
        'utilita' = 'утилита'
    }
    
    # Применяем замены для унификации
    foreach ($key in $commonReplacements.Keys) {
        if ($normalized -match $key) {
            $normalized = $normalized -replace $key, $commonReplacements[$key]
        }
    }
    
    # 9. Финальная чистка - удаляем все символы, кроме букв, цифр и пробелов
    $normalized = $normalized -replace '[^а-яa-z0-9\s]', ''
    $normalized = $normalized -replace '\s+', ' '
    $normalized = $normalized.Trim()
    
    # Если после всех преобразований получилась пустая строка, возвращаем оригинал в нижнем регистре
    if ([string]::IsNullOrWhiteSpace($normalized)) {
        return $Name.ToLower()
    }
    
    return $normalized
}

# Альтернативная нормализация - приводит всё к латинице для сравнения
function Normalize-ToLatin {
    param([string]$Name)
    
    if ([string]::IsNullOrWhiteSpace($Name)) {
        return ""
    }
    
    $normalized = $Name.ToLower()
    $normalized = Convert-ToLatin -Text $normalized
    
    # Удаляем версии и даты
    $normalized = $normalized -replace '[vV]\.?\s*[\d\.]+', ''
    $normalized = $normalized -replace '\d+\.\d+[\.\d]*', ''
    $normalized = $normalized -replace 'ot\s*\d+', ''
    $normalized = $normalized -replace '\d{8}', ''
    $normalized = $normalized -replace '\d{2}\.\d{2}\.\d{2,4}', ''
    
    # Удаляем номера в скобках
    $normalized = $normalized -replace '\s*\(\d+\)\s*', ' '
    
    $normalized = $normalized -replace '\s+', ' '
    $normalized = $normalized.Trim()
    
    # Удаляем "ceh" с номером
    $normalized = $normalized -replace 'ceh\s*\d+', ''
    
    if ([string]::IsNullOrWhiteSpace($normalized)) {
        return Convert-ToLatin -Text $Name.ToLower()
    }
    
    return $normalized
}

# Основная функция сравнения имен - проверяет совпадение в обе стороны
function Compare-NormalizedNames {
    param(
        [string]$Name1,
        [string]$Name2
    )
    
    if ([string]::IsNullOrWhiteSpace($Name1) -or [string]::IsNullOrWhiteSpace($Name2)) {
        return $false
    }
    
    $norm1 = Normalize-Name -Name $Name1
    $norm2 = Normalize-Name -Name $Name2
    
    $latin1 = Normalize-ToLatin -Name $Name1
    $latin2 = Normalize-ToLatin -Name $Name2
    
    # Сравниваем оба варианта нормализации
    $result = ($norm1 -eq $norm2) -or ($latin1 -eq $latin2) -or ($norm1 -eq $latin2) -or ($latin1 -eq $norm2)
    
    if ($result) {
        Write-Log "         (совпадение: '$Name1' = '$Name2')" -Color DarkGray
    }
    
    return $result
}

function Get-CleanName {
    param([string]$Name)
    
    $originalName = $Name
    $normalizedName = Normalize-Name -Name $Name
    
    $workshopSuffix = ""
    if ($normalizedName -match 'цех\s*(\d+)') {
        $workshopSuffix = " ЦЕХ $($matches[1])"
        $normalizedName = $normalizedName -replace 'цех\s*\d+', ''
    }
    
    $normalizedName = $normalizedName.Trim()
    $normalizedName = $normalizedName -replace '\s+', ' '
    
    $result = if ([string]::IsNullOrWhiteSpace($normalizedName)) { 
        $originalName 
    } else { 
        "$normalizedName$workshopSuffix" 
    }
    
    return $result.Trim()
}

function Get-Version {
    param([string]$Name)
    
    if ($Name -match '(\d+\.\d+(?:\.\d+)*)') {
        return $matches[1]
    }
    if ($Name -match '(\d{2}\.\d{2}\.\d{2})$') {
        return $matches[1]
    }
    if ($Name -match 'v(\d+\.\d+(?:\.\d+)*)') {
        return $matches[1]
    }
    return $null
}

function Get-ProdWorkshop {
    param(
        [string]$SourcePath,
        [string]$FolderName
    )
    
    $parentFolder = Split-Path $SourcePath -Parent
    $parentName = Split-Path $parentFolder -Leaf
    
    $workshopFromPath = $null
    if ($parentName -match 'Ceh_(\d+)') {
        $workshopFromPath = $matches[1]
    } elseif ($parentName -eq 'Ceh') {
        $workshopFromPath = "Общая"
    } elseif ($parentName -eq 'LPI') {
        $workshopFromPath = "LPI"
    }
    
    if ($workshopFromPath -eq "Общая") {
        return "Общая"
    }
    
    # Нормализуем имя папки для поиска цеха в названии
    $normalizedFolderName = Normalize-Name -Name $FolderName
    if ($normalizedFolderName -match 'цех\s*(\d+)') {
        $workshopInName = $matches[1]
        if ($workshopFromPath -eq $workshopInName) {
            return $workshopFromPath
        } else {
            return $null
        }
    }
    
    return $workshopFromPath
}

function Get-TestWorkshop {
    param([string]$FolderName)
    
    $normalizedFolderName = Normalize-Name -Name $FolderName
    if ($normalizedFolderName -match 'цех\s*(\d+)') {
        return $matches[1]
    }
    return "Общая"
}

function Should-CopyProgram {
    param(
        [string]$Workshop,
        [string]$ProgramName = "",
        [string]$ProgramType = "Prod"
    )
    
    if ($null -eq $Workshop) {
        Write-Log "      ⚠ Программа не соответствует цеху (пропуск)" -Color DarkYellow
        return $false
    }
    
    if ($Workshop -eq "Общая") {
        Write-Log "      ✅ Общая программа (копируется)" -Color Green
        return $true
    }
    
    if ($Workshop -eq $CURRENT_WORKSHOP) {
        Write-Log "      ✅ Программа для цеха $Workshop (копируется)" -Color Green
        return $true
    } else {
        Write-Log "      ❌ Программа для цеха $Workshop (пропуск)" -Color Red
        return $false
    }
}

function Copy-Program {
    param([string]$SourcePath, [string]$DestPath)
    
    $programName = Split-Path $SourcePath -Leaf
    $cleanName = Get-CleanName $programName
    $serverVersion = Get-Version $programName
    
    Write-Log "  📁 Копирование: $cleanName v$serverVersion" -Color Cyan
    
    try {
        if (-not (Test-Path $DestPath)) {
            Copy-Item -Path $SourcePath -Destination $DestPath -Recurse -Force -ErrorAction Stop
            Write-Log "    ✓ Скопировано" -Color Green
            $script:copiedPrograms[$cleanName] = $true
            return $true
        }
        
        $localVersion = Get-Version $DestPath
        
        if ($localVersion -eq $serverVersion) {
            Write-Log "    ✓ Версия актуальна (v$serverVersion), пропускаем" -Color Green
            $script:copiedPrograms[$cleanName] = $true
            return $true
        }
        
        Write-Log "    ⚠ Требуется обновление: v$localVersion → v$serverVersion" -Color Yellow
        Write-Log "       Удаляем старую версию..." -Color Yellow
        
        Remove-Item -Path $DestPath -Recurse -Force -ErrorAction SilentlyContinue
        Copy-Item -Path $SourcePath -Destination $DestPath -Recurse -Force -ErrorAction Stop
        
        Write-Log "    ✓ Обновлено до версии v$serverVersion" -Color Green
        $script:copiedPrograms[$cleanName] = $true
        return $true
        
    } catch {
        Write-Log "    ✗ Ошибка: $_" -Color Red
        return $false
    }
}

function Move-ToOtherFolder {
    param(
        [string]$SourcePath,
        [string]$DestDir,
        [string]$FolderName
    )
    
    if (-not (Test-Path $DestDir)) {
        try {
            New-Item -ItemType Directory -Path $DestDir -Force -ErrorAction Stop | Out-Null
            Write-Log "      ✓ Создана папка: $DestDir" -Color Green
        } catch {
            Write-Log "      ✗ Ошибка создания папки: $_" -Color Red
            return $false
        }
    }
    
    $destPath = Join-Path $DestDir $FolderName
    $counter = 1
    $finalDestPath = $destPath
    
    while (Test-Path $finalDestPath) {
        $nameWithoutExt = [System.IO.Path]::GetFileNameWithoutExtension($FolderName)
        $extension = [System.IO.Path]::GetExtension($FolderName)
        $finalDestPath = Join-Path $DestDir "$nameWithoutExt ($counter)$extension"
        $counter++
    }
    
    try {
        Move-Item -Path $SourcePath -Destination $finalDestPath -Force -ErrorAction Stop
        Write-Log "      ✓ Перемещено в: ТПО\$(Split-Path $finalDestPath -Leaf)" -Color Green
        return $true
    } catch {
        Write-Log "      ✗ Ошибка перемещения: $_" -Color Red
        return $false
    }
}

function Find-MatchingProgram {
    param(
        [string]$TargetName,
        [array]$ProgramList,
        [string]$TargetPath = ""
    )
    
    foreach ($program in $ProgramList) {
        if (Compare-NormalizedNames -Name1 $TargetName -Name2 $program.Name) {
            return $program
        }
    }
    return $null
}

function Create-Shortcuts-ForUser {
    param([string]$SourceDir, [string]$ShortcutName, [string]$UserDesktop, [string]$UserName = "пользователь")
    
    $shortcutDir = Join-Path $UserDesktop $ShortcutName
    if (-not (Test-Path $shortcutDir)) {
        try { New-Item -ItemType Directory -Path $shortcutDir -Force -ErrorAction Stop | Out-Null } catch { return 0 }
    }
    
    $programFolders = Get-ChildItem -Path $SourceDir -Directory -ErrorAction SilentlyContinue | Sort-Object Name
    if ($programFolders.Count -eq 0) { return 0 }
    
    Get-ChildItem -Path $shortcutDir -Filter "*.lnk" -ErrorAction SilentlyContinue | Remove-Item -Force
    
    $shell = New-Object -ComObject WScript.Shell
    $count = 0
    $processed = @{}
    
    foreach ($folder in $programFolders) {
        $folderName = $folder.Name
        $cleanName = Get-CleanName $folderName
        $version = Get-Version $folderName
        $hasWorkshopInName = $folderName -match 'ЦЕХ'
        
        $batFiles = Get-ChildItem -Path $folder.FullName -Recurse -Filter "*.bat" -ErrorAction SilentlyContinue
        $exeFiles = Get-ChildItem -Path $folder.FullName -Recurse -Include "*.exe" -ErrorAction SilentlyContinue |
            Where-Object { $_.Name -notlike "*.vshost.*" -and $_.Name -notlike "*vshost*" }
        
        $targetFile = $null
        if ($hasWorkshopInName -and $batFiles) {
            $targetFile = $batFiles | Select-Object -First 1
        } elseif ($exeFiles) {
            $targetFile = $exeFiles | Select-Object -First 1
        } else { continue }
        
        if ($targetFile.Extension -eq '.bat') {
            $shortcutItemName = [System.IO.Path]::GetFileNameWithoutExtension($targetFile.Name)
        } else {
            $shortcutItemName = if ($version) { "$cleanName v$version" } else { $cleanName }
        }
        
        $counter = 1
        $finalName = $shortcutItemName
        while ($processed.ContainsKey($finalName)) {
            $finalName = "$shortcutItemName ($counter)"
            $counter++
        }
        $processed[$finalName] = $true
        
        $shortcutPath = Join-Path $shortcutDir "$finalName.lnk"
        
        try {
            $shortcut = $shell.CreateShortcut($shortcutPath)
            $shortcut.TargetPath = $targetFile.FullName
            $shortcut.WorkingDirectory = $targetFile.DirectoryName
            $shortcut.Description = "Версия: $version"
            if ($targetFile.Extension -eq '.bat') {
                $possibleExe = Join-Path $targetFile.DirectoryName "$($targetFile.BaseName).exe"
                if (Test-Path $possibleExe) { $shortcut.IconLocation = $possibleExe }
            } else {
                $shortcut.IconLocation = $targetFile.FullName
            }
            $shortcut.Save()
            $count++
        } catch {}
    }
    
    [System.Runtime.Interopservices.Marshal]::ReleaseComObject($shell) | Out-Null
    return $count
}

function Create-Shortcuts-ForAllUsers {
    param([string]$SourceDir, [string]$ShortcutName)
    
    Write-Log "  🖹 Создание ярлыков: $ShortcutName..." -Color Yellow
    if (-not (Test-Path $SourceDir)) {
        Write-Log "  ❌ Папка не найдена" -Color Red
        return 0
    }
    
    $drives = [System.IO.DriveInfo]::GetDrives() | Where-Object { $_.DriveType -eq 'Fixed' -and $_.IsReady }
    $userProfiles = @()
    
    foreach ($drive in $drives) {
        $usersPath = Join-Path $drive.Name "Users"
        if (Test-Path $usersPath) {
            $users = Get-ChildItem -Path $usersPath -Directory -ErrorAction SilentlyContinue | 
                Where-Object { $_.Name -notin @('Public', 'All Users', 'Default', 'Default User', 'Administrator') -and $_.Name -notmatch '^\.' -and $_.Name -notlike '*$*' }
            $userProfiles += $users
        }
    }
    
    $uniqueUsers = @{}
    foreach ($user in $userProfiles) { $uniqueUsers[$user.Name] = $user }
    $userProfiles = $uniqueUsers.Values | Sort-Object Name
    
    if ($userProfiles.Count -eq 0) {
        return Create-Shortcuts-ForUser -SourceDir $SourceDir -ShortcutName $ShortcutName -UserDesktop ([Environment]::GetFolderPath("Desktop"))
    }
    
    $totalShortcuts = 0
    foreach ($user in $userProfiles) {
        $userDesktop = Join-Path $user.FullName "Desktop"
        if (Test-Path $userDesktop) {
            $totalShortcuts += Create-Shortcuts-ForUser -SourceDir $SourceDir -ShortcutName $ShortcutName -UserDesktop $userDesktop -UserName $user.Name
        }
    }
    return $totalShortcuts
}

# ============================================================================
# ОСНОВНАЯ ЛОГИКА
# ============================================================================

$startTime = Get-Date
$errorCount = 0

try {
    Write-Log "===========================================================" -Color Cyan
    Write-Log "  ТЕКУЩИЙ ЦЕХ: $CURRENT_WORKSHOP" -Color Green
    Write-Log "===========================================================" -Color Cyan
    Write-Log ""
    
    # 1. Проверка доступа к серверу
    Write-Log "ШАГ 1: Проверка доступа к серверу" -Color Cyan
    $allPathsAvailable = $true
    foreach ($path in $SOURCE_PROD + $SOURCE_TEST) {
        if (Test-Path $path) {
            Write-Log "  ✓ $path" -Color Green
        } else {
            Write-Log "  ✗ $path" -Color Red
            $allPathsAvailable = $false
            $errorCount++
        }
    }

    # 2. Создание папок
    Write-Log "`nШАГ 2: Создание папок" -Color Cyan
    foreach ($dir in @($BASE_DIR, $PROD_DIR, $TEST_DIR, $OTHER_DIR)) {
        if (-not (Test-Path $dir)) {
            try { New-Item -ItemType Directory -Path $dir -Force -ErrorAction Stop | Out-Null; Write-Log "  ✓ Создано: $dir" -Color Green } 
            catch { Write-Log "  ✗ Ошибка: $dir - $_" -Color Red; $errorCount++ }
        } else { Write-Log "  ✓ Существует: $dir" -Color Gray }
    }

    # 3. Копирование Действующих ТПО
    Write-Log "`nШАГ 3: Копирование ДЕЙСТВУЮЩИХ ТПО" -Color Cyan
    if ($allPathsAvailable) {
        $processedCount = 0; $skippedCount = 0
        foreach ($source in $SOURCE_PROD) {
            if (-not (Test-Path $source)) { continue }
            Write-Log "`n  📂 Источник: $(Split-Path $source -Leaf)" -Color Cyan
            $programs = Get-ChildItem -Path $source -Directory -ErrorAction SilentlyContinue
            foreach ($program in $programs) {
                $programName = $program.Name
                Write-Log "    🔍 $programName" -Color Gray
                $workshop = Get-ProdWorkshop -SourcePath $program.FullName -FolderName $programName
                if (-not (Should-CopyProgram -Workshop $workshop)) { $skippedCount++; continue }
                $destPath = Join-Path $PROD_DIR $programName
                Copy-Program -SourcePath $program.FullName -DestPath $destPath
                $processedCount++
            }
        }
        Write-Log "`n  📊 Скопировано: $processedCount, Пропущено: $skippedCount" -Color Cyan
    }

    # 4. Копирование Тестовых ТПО
    Write-Log "`nШАГ 4: Копирование ТЕСТОВЫХ ТПО" -Color Magenta
    if ($allPathsAvailable) {
        $processedCount = 0; $skippedCount = 0
        foreach ($source in $SOURCE_TEST) {
            if (-not (Test-Path $source)) { continue }
            Write-Log "`n  📂 Источник: Тестовые_ТПО" -Color Magenta
            $programs = Get-ChildItem -Path $source -Directory -ErrorAction SilentlyContinue
            foreach ($program in $programs) {
                $programName = $program.Name
                Write-Log "    🔍 $programName" -Color Gray
                $workshop = Get-TestWorkshop -FolderName $programName
                if (-not (Should-CopyProgram -Workshop $workshop)) { $skippedCount++; continue }
                $destPath = Join-Path $TEST_DIR $programName
                Copy-Program -SourcePath $program.FullName -DestPath $destPath
                $processedCount++
            }
        }
        Write-Log "`n  📊 Скопировано: $processedCount, Пропущено: $skippedCount" -Color Cyan
    }

    # 5. Результаты после копирования
    Write-Log "`nШАГ 5: Результаты после копирования" -Color Yellow
    $prodFolders = Get-ChildItem $PROD_DIR -Directory -ErrorAction SilentlyContinue
    $testFolders = Get-ChildItem $TEST_DIR -Directory -ErrorAction SilentlyContinue
    Write-Log "  Действующие ТПО: $($prodFolders.Count) программ" -Color Green
    Write-Log "  Тестовые ТПО: $($testFolders.Count) программ" -Color Magenta

    # 6. Создание ярлыков
    Write-Log "`nШАГ 6: Создание ярлыков" -Color Cyan
    $prodShortcuts = Create-Shortcuts-ForAllUsers -SourceDir $PROD_DIR -ShortcutName "Действующие ТПО"
    $testShortcuts = Create-Shortcuts-ForAllUsers -SourceDir $TEST_DIR -ShortcutName "Тестовые ТПО"

    # ============================================================================
    # ШАГ 7: ПРОВЕРКА ПРОГРАММ В ДЕЙСТВУЮЩИХ ТПО
    # ============================================================================
    Write-Log "`nШАГ 7: Проверка программ в Действующих ТПО (чужие цеха -> ТПО, сироты -> ТПО, старые версии -> удаление)" -Color Yellow

    # Собираем информацию о ВСЕХ программах на сервере с нормализацией имен
    $serverProgramsInfo = @{}
    foreach ($workshopFolder in $WORKSHOP_FOLDERS) {
        if (-not (Test-Path $workshopFolder)) { continue }
        $workshopName = Split-Path $workshopFolder -Leaf
        $workshopNumber = if ($workshopName -eq "Ceh") { "Общая" } 
                         elseif ($workshopName -match 'Ceh_(\d+)') { $matches[1] } 
                         elseif ($workshopName -eq "LPI") { "LPI" } 
                         else { "Unknown" }
        
        $serverPrograms = Get-ChildItem $workshopFolder -Directory -ErrorAction SilentlyContinue
        foreach ($prog in $serverPrograms) {
            $normalizedName = Normalize-Name -Name $prog.Name
            $version = Get-Version $prog.Name
            
            if (-not $serverProgramsInfo.ContainsKey($normalizedName)) {
                $serverProgramsInfo[$normalizedName] = @{
                    OriginalNames = @()
                    Workshops = @()
                    Versions = @{}
                    FullPaths = @()
                }
            }
            $serverProgramsInfo[$normalizedName].OriginalNames += $prog.Name
            $serverProgramsInfo[$normalizedName].Workshops += $workshopNumber
            $serverProgramsInfo[$normalizedName].FullPaths += $prog.FullName
            if ($version) {
                $serverProgramsInfo[$normalizedName].Versions[$version] = $workshopNumber
            }
        }
    }

    foreach ($key in $serverProgramsInfo.Keys) {
        $serverProgramsInfo[$key].Workshops = $serverProgramsInfo[$key].Workshops | Select-Object -Unique
        $serverProgramsInfo[$key].OriginalNames = $serverProgramsInfo[$key].OriginalNames | Select-Object -Unique
    }

    $movedToOther = 0
    $deletedOldVersions = 0
    $orphansMoved = 0
    $prodFolders = Get-ChildItem $PROD_DIR -Directory -ErrorAction SilentlyContinue

    foreach ($folder in $prodFolders) {
        $folderName = $folder.Name
        $localVersion = Get-Version $folderName
        $normalizedFolderName = Normalize-Name -Name $folderName
        Write-Log "  🔍 Проверка: $folderName" -Color Gray
        
        # Ищем совпадение в серверных программах с нормализацией
        $matchedProgram = $null
        $matchedNormalizedName = $null
        
        foreach ($serverNormalizedName in $serverProgramsInfo.Keys) {
            if (Compare-NormalizedNames -Name1 $folderName -Name2 $serverNormalizedName) {
                $matchedNormalizedName = $serverNormalizedName
                $matchedProgram = $serverProgramsInfo[$serverNormalizedName]
                break
            }
            # Также проверяем по оригинальным именам на сервере
            foreach ($originalName in $serverProgramsInfo[$serverNormalizedName].OriginalNames) {
                if (Compare-NormalizedNames -Name1 $folderName -Name2 $originalName) {
                    $matchedNormalizedName = $serverNormalizedName
                    $matchedProgram = $serverProgramsInfo[$serverNormalizedName]
                    break
                }
            }
            if ($matchedProgram) { break }
        }
        
        # Если программа не найдена на сервере -> сирота, в ТПО
        if (-not $matchedProgram) {
            Write-Log "     ⚠ Программа-сирота (нет на сервере)" -Color Yellow
            Write-Log "     📦 Перемещаем в папку ТПО..." -Color Yellow
            Move-ToOtherFolder -SourcePath $folder.FullName -DestDir $OTHER_DIR -FolderName $folderName
            $orphansMoved++
            continue
        }
        
        $programWorkshops = $matchedProgram.Workshops
        $workshopList = ($programWorkshops) -join ", "
        
        # Находим самую новую версию на сервере
        $serverVersions = $matchedProgram.Versions.Keys | Where-Object { $_ -ne $null } | Sort-Object { 
            $parts = $_ -split '\.'
            [int]$parts[0], [int]$parts[1], [int]$parts[2]
        } -Descending
        $latestServerVersion = $serverVersions | Select-Object -First 1
        
        # Сравниваем версии
        $needUpdate = $false
        if ($localVersion -and $latestServerVersion -and $localVersion -ne $latestServerVersion) {
            $localParts = $localVersion -split '\.'
            $serverParts = $latestServerVersion -split '\.'
            
            for ($i = 0; $i -lt [Math]::Max($localParts.Length, $serverParts.Length); $i++) {
                $localNum = if ($i -lt $localParts.Length) { [int]$localParts[$i] } else { 0 }
                $serverNum = if ($i -lt $serverParts.Length) { [int]$serverParts[$i] } else { 0 }
                if ($serverNum -gt $localNum) {
                    $needUpdate = $true
                    break
                }
                if ($serverNum -lt $localNum) { break }
            }
        }
        
        # Проверяем, используется ли программа текущим цехом
        $isUsedByCurrentWorkshop = ($programWorkshops -contains "Общая") -or ($programWorkshops -contains $CURRENT_WORKSHOP)
        
        if ($isUsedByCurrentWorkshop) {
            if ($needUpdate) {
                Write-Log "     ⚠ Устаревшая версия для цеха $CURRENT_WORKSHOP (локальная: v$localVersion, сервер: v$latestServerVersion)" -Color Yellow
                Write-Log "     🗑️ Удаляем старую версию" -Color Yellow
                try {
                    Remove-Item -Path $folder.FullName -Recurse -Force -ErrorAction Stop
                    Write-Log "        ✓ Удалено" -Color Green
                    $deletedOldVersions++
                } catch {
                    Write-Log "        ✗ Ошибка удаления: $_" -Color Red
                }
            } else {
                Write-Log "     ✅ Используется цехами: $workshopList (текущий цех $CURRENT_WORKSHOP использует)" -Color Green
            }
        } else {
            Write-Log "     ⚠ Используется цехами: $workshopList (текущий цех $CURRENT_WORKSHOP НЕ использует)" -Color Yellow
            Write-Log "     📦 Перемещаем в папку ТПО..." -Color Yellow
            Move-ToOtherFolder -SourcePath $folder.FullName -DestDir $OTHER_DIR -FolderName $folderName
            $movedToOther++
        }
    }
    
    Write-Log "`n  📊 ИТОГИ ШАГА 7:" -Color Cyan
    Write-Log "     Перемещено чужих цехов в ТПО: $movedToOther" -Color $(if ($movedToOther -gt 0) { "Yellow" } else { "Green" })
    Write-Log "     Удалено устаревших версий: $deletedOldVersions" -Color $(if ($deletedOldVersions -gt 0) { "Red" } else { "Green" })
    Write-Log "     Перемещено сирот в ТПО: $orphansMoved" -Color $(if ($orphansMoved -gt 0) { "Yellow" } else { "Green" })
    
    # ============================================================================
    # ШАГ 8: УДАЛЕНИЕ ДУБЛИКАТОВ
    # ============================================================================
    Write-Log "`nШАГ 8: УДАЛЕНИЕ ДУБЛИКАТОВ (оставляем самую новую версию)" -Color Red

    # 8.1 Действующие ТПО
    Write-Log "`n  Действующие ТПО:" -Color Yellow
    $deletedCount = 0

    $prodFolders = Get-ChildItem $PROD_DIR -Directory -ErrorAction SilentlyContinue
    $groups = @{}
    foreach ($folder in $prodFolders) {
        $normalizedName = Normalize-Name -Name $folder.Name
        $version = Get-Version $folder.Name
        if (-not $groups.ContainsKey($normalizedName)) {
            $groups[$normalizedName] = @()
        }
        $groups[$normalizedName] += @{
            Path = $folder.FullName
            Name = $folder.Name
            Version = $version
        }
    }

    foreach ($normalizedName in $groups.Keys) {
        $items = $groups[$normalizedName]
        if ($items.Count -gt 1) {
            $sorted = $items | Sort-Object { 
                $ver = $_.Version
                if ($ver) {
                    $parts = $ver -split '\.'
                    [int]$parts[0], [int]$parts[1], [int]$parts[2]
                } else { 0,0,0 }
            } -Descending
            
            $newest = $sorted[0]
            
            Write-Log "    ⚠ Найдено $($items.Count) дубликатов: $normalizedName" -Color Yellow
            Write-Log "       ✅ Оставляем: $($newest.Name) v$($newest.Version)" -Color Green
            
            for ($i = 1; $i -lt $sorted.Count; $i++) {
                Write-Log "       🗑️ Удаляем: $($sorted[$i].Name) v$($sorted[$i].Version)" -Color Red
                Remove-Item -Path $sorted[$i].Path -Recurse -Force -ErrorAction SilentlyContinue
                $deletedCount++
            }
        }
    }
    Write-Log "    Удалено дубликатов: $deletedCount" -Color $(if ($deletedCount -gt 0) { "Red" } else { "Green" })

    # 8.2 Тестовые ТПО
    Write-Log "`n  Тестовые ТПО:" -Color Magenta
    $testDeletedCount = 0

    $testFolders = Get-ChildItem $TEST_DIR -Directory -ErrorAction SilentlyContinue
    $testGroups = @{}
    foreach ($folder in $testFolders) {
        $normalizedName = Normalize-Name -Name $folder.Name
        $version = Get-Version $folder.Name
        if (-not $testGroups.ContainsKey($normalizedName)) {
            $testGroups[$normalizedName] = @()
        }
        $testGroups[$normalizedName] += @{
            Path = $folder.FullName
            Name = $folder.Name
            Version = $version
        }
    }

    foreach ($normalizedName in $testGroups.Keys) {
        $items = $testGroups[$normalizedName]
        if ($items.Count -gt 1) {
            $sorted = $items | Sort-Object { 
                $ver = $_.Version
                if ($ver) {
                    $parts = $ver -split '\.'
                    [int]$parts[0], [int]$parts[1], [int]$parts[2]
                } else { 0,0,0 }
            } -Descending
            
            $newest = $sorted[0]
            
            Write-Log "    ⚠ Найдено $($items.Count) дубликатов: $normalizedName" -Color Yellow
            Write-Log "       ✅ Оставляем: $($newest.Name) v$($newest.Version)" -Color Green
            
            for ($i = 1; $i -lt $sorted.Count; $i++) {
                Write-Log "       🗑️ Удаляем: $($sorted[$i].Name) v$($sorted[$i].Version)" -Color Red
                Remove-Item -Path $sorted[$i].Path -Recurse -Force -ErrorAction SilentlyContinue
                $testDeletedCount++
            }
        }
    }
    Write-Log "    Удалено дубликатов: $testDeletedCount" -Color $(if ($testDeletedCount -gt 0) { "Red" } else { "Green" })

    # 8.3 ТПО (архив) - удаление дубликатов
    Write-Log "`n  ТПО (архив):" -Color DarkYellow
    $otherDeletedCount = 0

    $otherFolders = Get-ChildItem $OTHER_DIR -Directory -ErrorAction SilentlyContinue
    $otherGroups = @{}
    foreach ($folder in $otherFolders) {
        $normalizedName = Normalize-Name -Name $folder.Name
        $version = Get-Version $folder.Name
        if (-not $otherGroups.ContainsKey($normalizedName)) {
            $otherGroups[$normalizedName] = @()
        }
        $otherGroups[$normalizedName] += @{
            Path = $folder.FullName
            Name = $folder.Name
            Version = $version
        }
    }

    foreach ($normalizedName in $otherGroups.Keys) {
        $items = $otherGroups[$normalizedName]
        if ($items.Count -gt 1) {
            $sorted = $items | Sort-Object { 
                $ver = $_.Version
                if ($ver) {
                    $parts = $ver -split '\.'
                    [int]$parts[0], [int]$parts[1], [int]$parts[2]
                } else { 0,0,0 }
            } -Descending
            
            $newest = $sorted[0]
            
            Write-Log "    ⚠ Найдено $($items.Count) дубликатов в архиве: $normalizedName" -Color Yellow
            Write-Log "       ✅ Оставляем: $($newest.Name) v$($newest.Version)" -Color Green
            
            for ($i = 1; $i -lt $sorted.Count; $i++) {
                Write-Log "       🗑️ Удаляем из архива: $($sorted[$i].Name) v$($sorted[$i].Version)" -Color Red
                Remove-Item -Path $sorted[$i].Path -Recurse -Force -ErrorAction SilentlyContinue
                $otherDeletedCount++
            }
        }
    }
    Write-Log "    Удалено дубликатов в архиве: $otherDeletedCount" -Color $(if ($otherDeletedCount -gt 0) { "Red" } else { "Green" })

    # 9. ПЕРЕМЕЩЕНИЕ ПРОГРАММ ИЗ КОРНЯ В ПРАВИЛЬНЫЕ ПАПКИ
    Write-Log "`nШАГ 9: Перемещение программ из корня C:\testsofft" -Color Cyan
    
    $rootFolders = Get-ChildItem $BASE_DIR -Directory -ErrorAction SilentlyContinue | Where-Object { 
        $_.Name -notin @("Действующие ТПО", "Тестовые ТПО", "ТПО")
    }
    
    $serverProgramsMap = @{}
    foreach ($source in $WORKSHOP_FOLDERS) {
        if (-not (Test-Path $source)) { continue }
        $serverPrograms = Get-ChildItem $source -Directory -ErrorAction SilentlyContinue
        $workshopName = Split-Path $source -Leaf
        $workshopNumber = if ($workshopName -eq "Ceh") { "Общая" } elseif ($workshopName -match 'Ceh_(\d+)') { $matches[1] } elseif ($workshopName -eq "LPI") { "LPI" } else { "Unknown" }
        
        foreach ($serverProg in $serverPrograms) {
            $normalizedName = Normalize-Name -Name $serverProg.Name
            if (-not $serverProgramsMap.ContainsKey($normalizedName)) {
                $serverProgramsMap[$normalizedName] = @{ 
                    Type = "Prod"
                    OriginalName = $serverProg.Name
                    Workshop = $workshopNumber
                }
            }
        }
    }
    
    foreach ($source in $SOURCE_TEST) {
        if (-not (Test-Path $source)) { continue }
        $serverPrograms = Get-ChildItem $source -Directory -ErrorAction SilentlyContinue
        foreach ($serverProg in $serverPrograms) {
            $normalizedName = Normalize-Name -Name $serverProg.Name
            if (-not $serverProgramsMap.ContainsKey($normalizedName)) {
                $serverProgramsMap[$normalizedName] = @{ 
                    Type = "Test"
                    OriginalName = $serverProg.Name
                    Workshop = "Общая"
                }
            }
        }
    }
    
    $movedCount = 0
    $deletedDuplicateCount = 0
    
    foreach ($folder in $rootFolders) {
        $folderName = $folder.Name
        $normalizedFolderName = Normalize-Name -Name $folderName
        Write-Log "  📁 Обработка: $folderName" -Color Yellow
        
        # Ищем совпадение в серверных программах
        $matchedServerInfo = $null
        foreach ($serverNormalizedName in $serverProgramsMap.Keys) {
            if (Compare-NormalizedNames -Name1 $folderName -Name2 $serverNormalizedName) {
                $matchedServerInfo = $serverProgramsMap[$serverNormalizedName]
                break
            }
        }
        
        if (-not $matchedServerInfo) {
            Write-Log "     ⏭️ Программа не найдена на сервере (оставляем)" -Color Cyan
            continue
        }
        
        $targetDir = if ($matchedServerInfo.Type -eq "Prod") { $PROD_DIR } else { $TEST_DIR }
        
        if ($matchedServerInfo.Type -eq "Prod" -and $matchedServerInfo.Workshop -ne "Общая" -and $matchedServerInfo.Workshop -ne $CURRENT_WORKSHOP) {
            Write-Log "     ⚠ Программа для другого цеха: $($matchedServerInfo.Workshop) (текущий: $CURRENT_WORKSHOP)" -Color Yellow
            Write-Log "     📦 Перемещаем в ТПО..." -Color Yellow
            Move-ToOtherFolder -SourcePath $folder.FullName -DestDir $OTHER_DIR -FolderName $folderName
            $movedCount++
            continue
        }
        
        $existingFolders = Get-ChildItem $targetDir -Directory -ErrorAction SilentlyContinue
        $duplicateFound = $false
        
        foreach ($existing in $existingFolders) {
            if (Compare-NormalizedNames -Name1 $folderName -Name2 $existing.Name) {
                $duplicateFound = $true
                Write-Log "     ⚠ Дубликат уже существует: $($existing.Name)" -Color Yellow
                Write-Log "     🗑️ Удаляем текущую папку: $folderName" -Color Red
                try {
                    Remove-Item -Path $folder.FullName -Recurse -Force -ErrorAction Stop
                    $deletedDuplicateCount++
                    Write-Log "        ✓ Удалено" -Color Green
                } catch {
                    Write-Log "        ✗ Ошибка: $_" -Color Red
                }
                break
            }
        }
        
        if (-not $duplicateFound) {
            Write-Log "     📦 Перемещаем в: $(Split-Path $targetDir -Leaf)" -Color Green
            $destPath = Join-Path $targetDir $folderName
            try {
                Move-Item -Path $folder.FullName -Destination $destPath -Force -ErrorAction Stop
                Write-Log "        ✓ Перемещено" -Color Green
                $movedCount++
            } catch {
                Write-Log "        ✗ Ошибка: $_" -Color Red
            }
        }
    }
    
    Write-Log "  Перемещено программ из корня: $movedCount" -Color Green
    Write-Log "  Удалено дубликатов из корня: $deletedDuplicateCount" -Color $(if ($deletedDuplicateCount -gt 0) { "Red" } else { "Green" })
    
    # 10. Удаление пустых папок
    Write-Log "`nШАГ 10: Удаление пустых папок" -Color Cyan

    function Remove-EmptyFolders {
        param([string]$Path)
        $removed = 0
        if (-not (Test-Path $Path)) { return 0 }
        
        $folders = Get-ChildItem -Path $Path -Directory -ErrorAction SilentlyContinue
        
        foreach ($folder in $folders) {
            $items = Get-ChildItem -Path $folder.FullName -Force -ErrorAction SilentlyContinue
            if ($items.Count -eq 0) {
                try {
                    Remove-Item -Path $folder.FullName -Force -ErrorAction Stop
                    Write-Log "      🗑️ Удалена пустая папка: $($folder.FullName)" -Color DarkYellow
                    $removed++
                } catch {}
            }
        }
        return $removed
    }

    $emptyRemoved = Remove-EmptyFolders -Path $PROD_DIR
    $emptyRemoved += Remove-EmptyFolders -Path $TEST_DIR
    $emptyRemoved += Remove-EmptyFolders -Path $OTHER_DIR
    $emptyRemoved += Remove-EmptyFolders -Path $BASE_DIR

    Write-Log "  Удалено пустых папок: $emptyRemoved" -Color $(if ($emptyRemoved -gt 0) { "Yellow" } else { "Green" })
    
    # 11. ИТОГИ
    $endTime = Get-Date
    $duration = $endTime - $startTime
    
    $finalProd = Get-ChildItem $PROD_DIR -Directory -ErrorAction SilentlyContinue
    $finalTest = Get-ChildItem $TEST_DIR -Directory -ErrorAction SilentlyContinue
    $finalOther = Get-ChildItem $OTHER_DIR -Directory -ErrorAction SilentlyContinue
    $finalRoot = Get-ChildItem $BASE_DIR -Directory -ErrorAction SilentlyContinue | Where-Object { 
        $_.Name -notin @("Действующие ТПО", "Тестовые ТПО", "ТПО")
    }
    
    Write-Log "`n===========================================================" -Color Cyan
    Write-Log "  ✅ ГОТОВО!" -Color Green
    Write-Log "===========================================================" -Color Cyan
    Write-Log "  🏭 Текущий цех: $CURRENT_WORKSHOP" -Color Green
    Write-Log "  ⏱️  Время: $($duration.ToString('mm\:ss'))" -Color Yellow
    Write-Log "  ❌ Ошибок: $errorCount" -Color $(if ($errorCount -eq 0) { "Green" } else { "Red" })
    Write-Log "===========================================================" -Color Cyan
    Write-Log "  📂 Результат:" -Color White
    Write-Log "    - Действующие ТПО: $($finalProd.Count) программ" -Color Green
    Write-Log "    - Тестовые ТПО: $($finalTest.Count) программ" -Color Magenta
    Write-Log "    - ТПО (другие цеха + сироты): $($finalOther.Count) программ" -Color Yellow
    Write-Log "    - В корне C:\testsofft: $($finalRoot.Count) папок" -Color Gray
    Write-Log "    - Перемещено чужих цехов в ТПО: $movedToOther" -Color Yellow
    Write-Log "    - Удалено устаревших версий: $deletedOldVersions" -Color Red
    Write-Log "    - Перемещено сирот в ТПО: $orphansMoved" -Color Yellow
    Write-Log "    - Удалено дубликатов: $($deletedCount + $testDeletedCount + $otherDeletedCount)" -Color Red
    Write-Log "    - Перемещено из корня: $movedCount" -Color Green
    Write-Log "    - Удалено пустых папок: $emptyRemoved" -Color Yellow
    Write-Log "===========================================================" -Color Cyan
    Write-Log "  🖹 Ярлыки:" -Color White
    Write-Log "    - Действующие ТПО: $prodShortcuts ярлыков" -Color Green
    Write-Log "    - Тестовые ТПО: $testShortcuts ярлыков" -Color Magenta
    Write-Log "===========================================================" -Color Cyan

} catch {
    Write-Log "`n❌ ОШИБКА: $_" -Color Red
    Write-Log "Стек: $($_.ScriptStackTrace)" -Color Red
    $errorCount++
}