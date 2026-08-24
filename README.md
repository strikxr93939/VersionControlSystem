# VersionControl System

Система мониторинга и контроля версий программного обеспечения на компьютерах предприятия.

Агенты на машинах отслеживают запущенные приложения, сверяют их версии с политиками сервера и сообщают о нарушениях в реальном времени. Дополнительно система умеет выдавать агентам задачи синхронизации/обновления ТПО (цехового ПО) и выполнять их на удалённых машинах.

---

## Возможности

- **Мониторинг процессов** — агент каждые 10 секунд сканирует запущенные процессы и сверяет их версии с активными политиками.
- **Политики версий** — предупреждение (`Warned`), мягкая блокировка (`SoftBlock`), принудительное завершение (`Killed`), временная блокировка (`TimedBlock`).
- **Определение версий** — из PE-ресурсов exe, имени папки, имени файла или имени процесса (в порядке приоритета).
- **Онлайн-статус компьютеров** — heartbeat каждые ~30 секунд, уведомление об оффлайне при остановке агента.
- **Задачи ТПО** — сервер ставит агенту задачи `UpdateTPO` / `CheckTPO`, агент выполняет скрипт синхронизации и возвращает лог результата.
- **Массовое обновление** — постановка задачи `UpdateTPO` всем компьютерам из БД или компьютерам конкретного цеха.
- **Привязка к цеху** — цех компьютера определяется автоматически из скрипта синхронизации (`$CURRENT_WORKSHOP = "7"`).
- **Обновления в реальном времени** — админ-панель получает события через SignalR.

## Компоненты

| Компонент | Технологии | Назначение |
|---|---|---|
| **Admin Panel** | React, SignalR | Дашборд: нарушения, политики, компьютеры, задачи ТПО |
| **API** | ASP.NET Core Web API, EF Core, SQLite, SignalR | Хранение данных, REST API, Swagger, события для UI |
| **Agent** | .NET Worker Service | Работает на компьютерах пользователей, следит за процессами и выполняет задачи |

Порты (локально): Admin Panel `http://localhost:3000`, API/Swagger `http://localhost:5186/swagger`.

## Структура проекта

```text
VersionControlSystem/
├── backend/
│   ├── VersionControl.Api/            # REST API, SignalR hub, контроллеры
│   ├── VersionControl.Application/    # интерфейсы репозиториев
│   ├── VersionControl.Domain/         # сущности и перечисления
│   ├── VersionControl.Infrastructure/ # EF Core, миграции, AppDbContext
│   └── VersionControl.Shared/         # общие DTO
├── agent/
│   ├── versioncontrol.agent/          # агент (Worker Service)
│   │   ├── Services/                  # сканер процессов, политики, heartbeat, задачи ТПО
│   │   └── batnikcheck_folders.ps1    # скрипт синхронизации ТПО (источник истины цеха)
│   └── versioncontrol.agent.tests/    # unit-тесты агента
├── admin-client/                      # React-админка
│   └── src/                           # App.js, api.js, signalr.js
├── deploy/
│   └── install-service.ps1            # установка агента как Windows-службы
├── scripts/                           # seed-скрипты для политик
├── examples/
│   └── update-tpo.bat                 # пример bat-обработчика задачи ТПО
├── start-all.ps1                      # запуск всех компонентов одной командой
└── fix-db.ps1                         # аварийное восстановление БД
```

## Быстрый старт (Windows)

Запустить все компоненты из корня репозитория:

```powershell
powershell -ExecutionPolicy Bypass -File start-all.ps1
```

Флаги:

```powershell
# Только API
powershell -ExecutionPolicy Bypass -File start-all.ps1 -ApiOnly

# API + Agent, без фронтенда
powershell -ExecutionPolicy Bypass -File start-all.ps1 -NoFrontend
```

Скрипт задаёт `NODE_OPTIONS=--openssl-legacy-provider` для совместимости `react-scripts`.

### Ручной запуск

```bash
# 1) API
cd backend/VersionControl.Api
dotnet run

# 2) Agent
cd agent/versioncontrol.agent
dotnet run

# 3) Admin Panel
cd admin-client
npm install
npm start
```

Адрес API для админки задаётся в `admin-client/.env` (`REACT_APP_API_URL`), по умолчанию — `http://localhost:5186`. Файл `.env` в репозиторий не коммитится.

## Деплой агента на компьютеры

Агент собирается в однофайловый self-contained exe и устанавливается как Windows-служба с автозапуском:

```powershell
powershell -ExecutionPolicy Bypass -File deploy\install-service.ps1
```

Параметры установки:

| Параметр | По умолчанию | Описание |
|---|---|---|
| `-ExePath` | `deploy\agent-published\versioncontrol.agent.exe` | путь к exe агента |
| `-ApiUrl` | `http://10.6.22.87:5186/` | адрес API |
| `-Workshop` | `7` | цех (запасной вариант, если не определён из скрипта) |
| `-ScriptPath` | `C:\techsoft\ТПО\batnik\batnikcheck_folders.ps1` | путь к скрипту синхронизации ТПО |
| `-SkipPublish` | — | не пересобирать агент, если exe уже существует |

Служба: `VersionControlAgent`, тип запуска Automatic, автоматический рестарт после сбоев.

Конфигурация exe задаётся переменными окружения уровня Machine (`Api__BaseUrl`, `Tpo__Workshop`, `Tpo__ScriptPath`, `Tpo__TimeoutMinutes`).

**Цех компьютера** агент читает из строки `$CURRENT_WORKSHOP = "N"` внутри скрипта синхронизации, лежащего на машине (`C:\techsoft\ТПО\batnik\batnikcheck_folders.ps1`). Если скрипт не найден или строка отсутствует — используется `Tpo:Workshop` из конфигурации.

## Задачи ТПО

- Админ ставит задачу `UpdateTPO` / `CheckTPO` на конкретный компьютер или массово на цех/все компьютеры (вкладка «Компьютеры»).
- Агент забирает задачу (`GET api/agent-tasks/pending`), запускает скрипт синхронизации через PowerShell с параметрами `-TaskType` и `-Workshop`, ожидает завершения (таймаут 30 минут).
- Результат (лог + код возврата) отправляется в API и отображается во вкладке «Задачи ТПО».

## API (основные роуты)

| Метод | Роут | Назначение |
|---|---|---|
| GET/POST | `api/policies` | политики версий |
| GET | `api/violations` | нарушения |
| GET/POST | `api/computers` | компьютеры, регистрация |
| POST | `api/computers/heartbeat` | heartbeat агента |
| POST | `api/computers/offline` | уведомление об оффлайне |
| GET | `api/agent-tasks/pending` | очередь задач для агента |
| POST | `api/agent-tasks/bulk-update-tpo` | массовая постановка UpdateTPO |
| POST | `api/tpo-sync/report` | отчёт о выполнении синхронизации ТПО |
| GET | `api/tpo-sync/history` | история синхронизаций |

Полная документация — в Swagger: `http://localhost:5186/swagger`.

## Тесты

```bash
cd agent/versioncontrol.agent.tests
dotnet test
```

## Полезные файлы

- `AGENT_CAPABILITIES.md` — подробное описание логики работы агента.
- `deploy/install-service.ps1` — установка агента как службы.
- `scripts/seed-policies.ps1` — наполнение БД тестовыми политиками.
