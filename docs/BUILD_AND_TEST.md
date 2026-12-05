# Сборка и проверка AI-REALTY

## Локальная проверка

Запускать команды из корня репозитория в PowerShell:

```powershell
dotnet --info
dotnet tool restore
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
- Первая миграция создана вручную и проверена Windows CI.
- Добавлены `AppDbContextModelSnapshot` и `AppDbContextFactory`; snapshot хранит отдельную копию конфигурации модели.
- Локальный tool manifest закрепляет `dotnet-ef` версии 10.0.13. Команда проверки: `dotnet ef migrations has-pending-model-changes --project .\\src\\AIRealty.Infrastructure\\AIRealty.Infrastructure.csproj --startup-project .\\src\\AIRealty.Infrastructure\\AIRealty.Infrastructure.csproj`.
- Windows CI проверяет отсутствие расхождений runtime-модели и snapshot как через integration test, так и через CLI.
- Автоматическая ротация backup-файлов пока не реализована.

## Автоматическая проверка

GitHub Actions workflow `.github/workflows/build.yml` выполняет restore, Release build и тесты на Windows runner после push в main и при pull request в main.

Последняя проверенная сборка до добавления snapshot (новый workflow ожидается):
- Commit: `c2cc2d20b3d6f2208cc3c3b4e096b1e4527b88c3`.
- Workflow run: [47140117539](https://github.com/cosmlool/AI-REALTY/actions/runs/47140117539).
- Release build: 0 warnings, 0 errors.
- Tests: 10 passed (3 Domain + 7 Infrastructure).

## Ограничения текущего каркаса

- WPF shell компилируется, но его запуск на реальном Windows desktop ещё не проверен.
- Полноценные WPF страницы, ViewModels и сценарии навигации пока не реализованы.
- Реальные источники объявлений, объектов и контактов не подключены.
- Scheduler/orchestration сбора, AI provider, map provider и secure secrets storage пока не реализованы.

## Проверка после добавления EF snapshot

- Run 47141269694 для commit `86f181a1c125f6746726aa3d43b39c1815b12c44` остановился на Restore: NuGet Audit выдал NU1902/NU1903 для транзитивных `System.Security.Cryptography.Pkcs 9.0.0` и `System.Security.Cryptography.Xml 9.0.0`. Build, Test и snapshot CLI были пропущены.
- Добавлены прямые зависимости на исправленные .NET 10 версии: Pkcs 10.0.13 и Xml 10.0.10.
- Повторный run 47142021064 для commit `1d02c6f7c3cd7836046a2cdb05297e032bb3fbc9` запущен; итог пока ожидается.


## Диагностика EF Core model snapshot

- Run 47142291614: NuGet restore успешно завершился; Release build — 0 warnings / 0 errors; 3 Domain tests passed; Infrastructure — 5 passed / 3 failed.
- Падения вызваны `PendingModelChangesWarning`: ручной `AppDbContextModelSnapshot` расходится с runtime model. Миграционные тесты остановлены EF Core до применения SQL.
- В диагностическом run 47143432995 workflow временно запускает `dotnet ef migrations add SnapshotProbe` и выводит сгенерированную миграцию и diff snapshot. Результат ещё ожидается.

## EF Core 10.0.13 snapshot alignment

- Runtime EF Core, SQLite provider, Design package и `dotnet-ef` tool закреплены на 10.0.13.
- Ручной snapshot был неполным; заменён EF-generated snapshot с полной relational metadata.
- Диагностический `SnapshotProbe` не сохраняется как миграция: он выявил только расхождение snapshot с уже существующей схемой именования таблиц/индексов.
- Проверка после замены: Windows CI run 47143939849 (restore/build/tests/CLI) ещё выполнялся на момент записи.
## EF Core 10.0.13 и startup smoke test

- EF Core runtime, SQLite provider, Design package и локальный `dotnet-ef` закреплены на 10.0.13.
- Ручной snapshot заменён EF-generated snapshot с полной relational metadata.
- Windows CI run 47143939849: Release build — 0 warnings / 0 errors; 11 tests passed (3 Domain + 8 Infrastructure); `has-pending-model-changes` — no changes.
- Добавлен `DatabaseStartupTests`, проверяющий старт Generic Host и автоматическое применение миграций на временной файловой SQLite БД.
- Первый run 47144361082 выявил блокировку файла при cleanup теста; тест исправлен явным освобождением Host и отключением SQLite pooling.
- Повторная проверка: run 47144651868 завершилась успешно. Release build — 0 warnings / 0 errors; 3 Domain + 9 Infrastructure tests passed; EF CLI подтвердил отсутствие pending model changes.
## Источники данных

- Каталог источников и условий доступа: `docs/SOURCE_CATALOG_MOSCOW.md`.
- Стратегия подключения: `docs/adr/ADR-003-SOURCE-ACCESS.md`.
- Ни один внешний адаптер пока не подключён. Первый кандидат — набор data.mos.ru о нежилых помещениях городской собственности; до реализации требуется подтвердить актуальный паспорт, лицензию, API/экспорт и квоты.

## Windows App Notifications — активация по нажатию

- Рабочие уведомления включают action=open-offer, requestId и offerId; при нажатии приложение открывает соответствующую заявку и выделяет предложение.
- Обработчик AppNotificationManager.NotificationInvoked подписывается до Register(). Для unpackaged desktop apps Windows App SDK регистрирует текущий процесс как COM server; обработка аргументов должна поддерживать активацию при работающем и закрытом приложении.
- Официальная документация: [App notifications quickstart](https://learn.microsoft.com/windows/apps/develop/notifications/app-notifications/app-notifications-quickstart), [AppNotificationManager.Register](https://learn.microsoft.com/windows/windows-app-sdk/api/winrt/microsoft.windows.appnotifications.appnotificationmanager.register).
- Автоматическая Windows CI run 47563638232: Release build success; Domain 3/3; Infrastructure 63/63; 66/66; EF Core snapshot clean.
- CI не имитирует системный toast click и COM activation. На целевой машине отдельно проверить: клик при запущенном приложении; клик после полного закрытия приложения; отключённые системные уведомления; отсутствие/наличие Windows App Runtime.
