# ADR-001: базовый desktop-стек AI-REALTY

- Дата: 2026-12-03
- Статус: принято для MVP
- Контекст: персональное Windows-приложение для коммерческой недвижимости; Windows 10/11, русский интерфейс, локальная SQLite, интерактивная карта, периодический сбор данных и облачный AI.

## Решение

Использовать:
- C# / .NET 10 LTS;
- WPF для desktop UI;
- MVVM для слоя представления;
- .NET Generic Host для DI, конфигурации, логирования и фоновых задач;
- EF Core SQLite provider для локальной базы;
- HttpClient / IHttpClientFactory для HTTP;
- System.Text.Json для JSON;
- WebView2 только для встроенной карты;
- отдельные встроенные source adapters за общим контрактом.

## Обоснование

- .NET 10 является активной LTS-версией с поддержкой до 14.11.2028; .NET 11 на дату решения — STS.
- WPF — зрелая Windows-only технология с XAML, binding, controls, styles и layout.
- Единый основной язык C# снижает количество независимых стеков и упрощает поддержку Windows-клиента.
- EF Core имеет официальный SQLite provider.
- Generic Host предоставляет DI, logging, configuration, application lifetime и hosted services.
- WebView2 позволяет ограничить web UI картой, сохраняя остальное приложение нативным WPF.

## Рассмотренные альтернативы

### Tauri 2
Плюсы: компактная оболочка, веб-технологии UI, Rust backend.
Минусы для текущего проекта: Rust и C++ Build Tools как дополнительные build prerequisites; два языка/стека; нет убедительного выигрыша для Windows-only приложения с локальной БД и .NET-ориентированной фоновой логикой.

### Electron
Плюсы: зрелая веб-экосистема и быстрая сборка интерфейса.
Минусы: более тяжёлая runtime-оболочка и дублирование возможностей, которые доступны нативно в .NET/WPF.

## Последствия и ограничения

- WPF работает только на Windows — это соответствует текущей цели.
- WebView2 требует поддерживаемую версию Windows; карта ориентируется на Windows 10 22H2 и Windows 11.
- Обычная поддержка Windows 10 завершилась 14.10.2025. Совместимость приложения не заменяет обновления безопасности ОС; пользователю Windows 10 нужен ESU или переход на поддерживаемую ОС.
- Провайдер карты и AI не выбираются этим ADR.
- Первый источник данных не выбран; перед интеграцией нужно проверить его условия и технические ограничения.
- Installer/update strategy остаётся отдельным решением.

## Источники

- .NET Support Policy: https://dotnet.microsoft.com/en-us/platform/support/policy
- WPF overview: https://learn.microsoft.com/en-us/dotnet/desktop/wpf/overview
- EF Core SQLite provider: https://learn.microsoft.com/en-us/ef/core/providers/sqlite/
- .NET Generic Host: https://learn.microsoft.com/en-us/dotnet/core/extensions/generic-host
- WebView2 supported Windows versions: https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution
- Windows 10 end of support: https://learn.microsoft.com/en-us/windows/release-health/release-information
