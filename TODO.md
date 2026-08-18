# TODO: Запуск скрипта batnikcheck_folders.ps1 при обновлении ТПО

## Шаги
- [x] 1. Заменить `agent/versioncontrol.agent/appsettings.json` на предоставленный контент (Workshop:"7", ScriptPath:"batnikcheck_folders.ps1")
- [x] 2. Добавить `batnikcheck_folders.ps1` в `deploy/agent-published/`
- [x] 3. Добавить `batnikcheck_folders.ps1` в `agent/versioncontrol.agent/deploy/agent-published/`
- [x] 4. Добавить `batnikcheck_folders.ps1` в `agent/published/`
- [x] 5. Обновить `deploy/agent-published/appsettings.json` на новый контент (Workshop:"7")
- [x] 6. Обновить `agent/versioncontrol.agent/deploy/agent-published/appsettings.json` на новый контент (Workshop:"7")
- [x] 7. Обновить `agent/published/appsettings.json` на новый контент (Workshop:"7")

## Проверка
- [x] Скрипт присутствует рядом с exe во всех трёх папках развёртывания
