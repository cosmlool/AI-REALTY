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
- `src/AIRealty.Infrastructure` — EF Core / SQLite.
- `src/AIRealty.Integrations` — адаптеры внешних источников.
- `src/AIRealty.Desktop` — WPF-приложение.
- `tests/AIRealty.Domain.Tests` — доменные тесты.

## Сборка и запуск

Из корня репозитория:

```powershell
dotnet restore .\AI-REALTY.sln
dotnet build .\AI-REALTY.sln
dotnet test .\AI-REALTY.sln
dotnet run --project .\src\AIRealty.Desktop\AIRealty.Desktop.csproj
```

Локальная БД создаётся в `%LOCALAPPDATA%\AI-REALTY\ai-realty.db` при первом использовании контекста. Миграции и автоматическое создание схемы будут добавлены следующим этапом.

## Важно

Реальные источники объявлений, объектов и собственников пока не подключены. Приложение не подтверждает юридическое право собственности по косвенным признакам. Источник, роль контакта и статус проверки должны оставаться видимыми.
