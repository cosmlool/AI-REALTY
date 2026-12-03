# AI-REALTY

Персональное Windows-приложение для коммерческой недвижимости Москвы и Московской области.

## Два контура поиска

- Объявления об аренде и продаже.
- Прямое обнаружение объектов, потенциальных собственников, управляющих компаний и опубликованных контактов.

## Требования для разработки

- Windows 10 22H2 / Windows 11.
- .NET 10 SDK.
- Visual Studio 2026 с workload **.NET desktop development** либо .NET CLI.

## Структура

- `src/AIRealty.Domain` — доменная модель.
- `src/AIRealty.Application` — контракты и прикладные абстракции.
- `src/AIRealty.Infrastructure` — EF Core / SQLite, миграции и резервное копирование перед обновлением схемы.
- `src/AIRealty.Integrations` — адаптеры внешних источников.
- `src/AIRealty.Desktop` — WPF-приложение.
- `tests/AIRealty.Domain.Tests` — доменные тесты.
- `tests/AIRealty.Infrastructure.Tests` — SQLite integration tests.

## Сборка и запуск

Из корня репозитория:

```powershell
dotnet restore .\AI-REALTY.sln
dotnet build .\AI-REALTY.sln --configuration Release
dotnet test .\AI-REALTY.sln --configuration Release
dotnet run --project .\src\AIRealty.Desktop\AIRealty.Desktop.csproj
```

Локальная БД: `%LOCALAPPDATA%\AI-REALTY\ai-realty.db`. При старте приложения ожидающие EF Core миграции применяются автоматически. Перед изменением существующей файловой БД создаётся backup в подпапке `backups`.

## Текущее состояние

Полная MVP-модель SQLite и начальная миграция созданы и проверены в Windows CI. WPF shell компилируется, но его запуск на реальном desktop ещё предстоит проверить. Реальные источники объявлений, объектов и собственников, карта и AI-провайдер пока не подключены.

AI-REALTY не подтверждает юридическое право собственности по косвенным признакам. Источник, роль контакта, доказательная база и статус проверки должны оставаться видимыми.
