# Сборка и проверка AI-REALTY

## Локальная проверка

Запускать команды из корня репозитория в PowerShell:

```powershell
dotnet --info
dotnet restore .\AI-REALTY.sln
dotnet build .\AI-REALTY.sln --configuration Release
dotnet test .\AI-REALTY.sln --configuration Release
dotnet run --project .\src\AIRealty.Desktop\AIRealty.Desktop.csproj
```

WPF-проект предназначен для Windows. Для восстановления и сборки на не-Windows хосте в проекте включён EnableWindowsTargeting, но запуск UI возможен только на Windows.

## SQLite и миграции

- Полная MVP-схема включает 15 сущностей из `docs/DATA_MODEL_MVP.md`.
- Начальная миграция: `20261203170000_InitialCreate`.
- При запуске Generic Host сервис `DatabaseMigrationHostedService` проверяет ожидающие миграции и применяет их до показа главного окна.
- Если существует непустая файловая БД и есть ожидающие миграции, перед обновлением создаётся backup в `%LOCALAPPDATA%\AI-REALTY\backups`.
- Миграция проверяется интеграционным тестом на SQLite in-memory через `Database.MigrateAsync()`.
- Первая миграция создана вручную и проверена Windows CI. EF Core model snapshot и design-time factory ещё нужно добавить перед созданием следующей миграции.
- Автоматическая ротация backup-файлов пока не реализована.

## Автоматическая проверка

GitHub Actions workflow `.github/workflows/build.yml` выполняет restore, Release build и тесты на Windows runner после push в main и при pull request в main.

Последняя проверенная сборка:
- Commit: `c2cc2d20b3d6f2208cc3c3b4e096b1e4527b88c3`.
- Workflow run: [47140117539](https://github.com/cosmlool/AI-REALTY/actions/runs/47140117539).
- Release build: 0 warnings, 0 errors.
- Tests: 10 passed (3 Domain + 7 Infrastructure).

## Ограничения текущего каркаса

- WPF shell компилируется, но его запуск на реальном Windows desktop ещё не проверен.
- Полноценные WPF страницы, ViewModels и сценарии навигации пока не реализованы.
- Реальные источники объявлений, объектов и контактов не подключены.
- Scheduler/orchestration сбора, AI provider, map provider и secure secrets storage пока не реализованы.
