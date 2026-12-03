# Сборка и проверка AI-REALTY

## Локальная проверка

Запускать команды из корня репозитория в PowerShell:

```powershell
dotnet --info
dotnet restore .\AI-REALTY.sln
dotnet build .\AI-REALTY.sln --configuration Release
dotnet test .\AI-REALTY.sln --configuration Release
```

WPF-проект предназначен для Windows. Для восстановления и сборки на не-Windows хосте в проекте включён EnableWindowsTargeting, но запуск UI возможен только на Windows.

## Автоматическая проверка

GitHub Actions workflow `.github/workflows/build.yml` выполняет restore, Release build и тесты на Windows runner после push в main и при pull request в main.

## Ограничения текущего каркаса

- Первая EF Core модель включает базовые таблицы Source, Listing, Property, PropertyLead, Contact, OwnerLead, PropertyContact и ContactEvidence.
- Остальные таблицы из полной спецификации модели будут добавляться отдельными небольшими шагами с тестами связей и ограничений.
- Автоматическая миграция и первая миграция пока не добавлены. Тесты используют EnsureCreated только на временной SQLite in-memory базе.
- Реальные источники и AI-провайдеры не подключены.
