# VersionControl System — мониторинг и контроль версий ПО

Production-ready система для мониторинга версий программ на компьютерах и применения политик (предупреждения/уведомления/блокировки) при несоответствии.

---

## Компоненты

- **Admin Panel (React + SignalR)**: дашборд с обновлениями в реальном времени.
- **API (ASP.NET Core Web API)**: хранение данных в **SQLite**, REST API + Swagger, события для UI через **SignalR**.
- **Agent (.NET Worker Service)**: на компьютерах пользователей/серверов — сканирует процессы, определяет версии и отправляет нарушения в API.

Порты (локально):
- Admin Panel: `http://localhost:3000`
- API / Swagger: `http://localhost:5186/swagger`

---

## Быстрый старт (Windows, из корня репозитория)

Запустить все компоненты одним скриптом:

```powershell
powershell -ExecutionPolicy Bypass -File start-all.ps1
```

Результат:
- API: `http://localhost:5186`
- Swagger: `http://localhost:5186/swagger`
- Admin Panel: `http://localhost:3000`

Флаги:

```powershell
# Только API
powershell -ExecutionPolicy Bypass -File start-all.ps1 -ApiOnly

# API + Agent, без фронтенда
powershell -ExecutionPolicy Bypass -File start-all.ps1 -NoFrontend
```

Скрипт дополнительно задаёт `NODE_OPTIONS=--openssl-legacy-provider` для совместимости `react-scripts`.

---

## Ручной запуск (если нужно)

### 1) API

```bash
cd backend/VersionControl.Api
dotnet run
```

Swagger: `http://localhost:5186/swagger`

### 2) Agent

```bash
cd agent/versioncontrol.agent
dotnet run
```

### 3) Admin Panel

```bash
cd admin-client
npm install
npm start
```

---

## Мини-тест end-to-end

1) Создайте тестовую политику через Swagger:

`POST /api/policies`

```json
{
  "programPattern": "notepad",
  "minVersion": "99.0.0.0",
  "blockType": 0,
  "workshop": "Test",
  "message": "Notepad version too old",
  "isActive": true,
  "startTime": "2026-01-01T00:00:00Z"
}
```

2) Откройте **Notepad** на компьютере, где запущен Agent.

3) Через ~10 секунд проверьте Admin Panel — нарушение должно появиться (обновление через SignalR).

4) Проверка данных через API:

`GET /api/violations`

---

## Структура проекта

```text
VersionControlSystem/
├── backend/                 # API и бизнес-логика (слои Application/Domain/Infrastructure)
│   └── VersionControl.Api/
├── agent/                   # Agent (Worker Service)
│   └── versioncontrol.agent/
└── admin-client/           # React UI
    └── src/
        ├── App.js            # компоненты/вкладки
        ├── api.js            # запросы к API
        └── signalr.js        # подключение SignalR
```

