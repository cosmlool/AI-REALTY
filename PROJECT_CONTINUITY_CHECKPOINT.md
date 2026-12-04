# AI-REALTY — контрольная точка проекта

Дата: 2026-12-04
Версия документа: 1.14
Статус: этап 017 прошёл Windows CI; этап 018 реализован, исправлен compile failure тестового hybrid adapter, повторный Windows CI выполняется

## Назначение

AI-REALTY — персональное Windows-приложение для поиска объявлений и прямого обнаружения коммерческих объектов, потенциальных собственников и представителей, с анализом сведений и ведением контактов.

## Подтверждённые требования

- Windows 10 и Windows 11; русский интерфейс.
- Москва и Московская область.
- Коммерческая недвижимость: аренда и продажа.
- Локальное хранение: SQLite.
- Анализ объявлений и найденных сведений: облачный AI с ограничением передаваемых данных.
- Целевой мониторинг: каждые 5 минут, пока приложение запущено.
- Основные разделы: карта, список объектов, клиенты и заявки.
- Источники объявлений подключаются отдельными модулями.
- Два равноправных контура поиска: объявления и прямое обнаружение объектов/потенциальных собственников/представителей.
- Прямой поиск должен находить объекты даже без опубликованных объявлений, организации-владельцев и опубликованные контакты для связи.

## Текущее состояние — фактически выполнено

- Репозиторий: https://github.com/cosmlool/AI-REALTY
- Ветка: `main`.
- Добавлены контрольная точка, журнал и предварительная архитектура.
- Выполнено сравнение desktop-подходов и принято решение по базовому стеку.
- Создан ADR-001 с обоснованием технологического выбора.
- Спроектирована модель данных SQLite и контракты Source Adapter / AI Provider.
- Создан docs/DATA_MODEL_MVP.md и ADR-002.
- Обновлена архитектура и журнал (Запись 003).
- По запросу пользователя принято направление прямого поиска объектов и потенциальных собственников; обновлены модель данных, ADR-002, архитектура и журнал (Запись 004).
- Добавлены проектные сущности PropertyLead, OwnerLead, PropertyContact, ContactEvidence и контракты прямого обнаружения.
- Созданы solution и начальные проекты Domain, Application, Infrastructure, Integrations, Desktop, Domain.Tests и Infrastructure.Tests.
- Реализованы все 15 сущностей из docs/DATA_MODEL_MVP.md: Source, Listing, Property, PropertyLead, OwnerLead, PropertyContact, ContactEvidence, Contact, ListingSnapshot, DealRequest, DealRequestLocation, ContactListing, AIAnalysis, CollectionRun и PropertyMatchCandidate.
- Расширен AppDbContext: связи, индексы, частичные уникальные индексы и SQLite CHECK constraints для цен, площадей, координат, confidence scores, диапазонов заявок, счётчиков сбора, evidence target и порядка пары дублей.
- Добавлена начальная миграция `20261203170000_InitialCreate`; миграция вручную описана SQL и проверена реальным вызовом `Database.MigrateAsync()` в SQLite in-memory тесте.
- Добавлен DatabaseMigrationHostedService: перед применением ожидающих миграций существующая файловая БД резервируется в подпапку `backups`, затем вызывается EF Core MigrateAsync. Сервис подключён к Generic Host и запускается до показа главного окна.
- Добавлены тесты полной схемы и ограничений SQLite. Windows CI run 47140117539 для commit c2cc2d20b3d6f2208cc3c3b4e096b1e4527b88c3 завершился успешно: restore; Release build — 0 warnings / 0 errors; 10 тестов пройдены (3 Domain + 7 Infrastructure). Ссылка: https://github.com/cosmlool/AI-REALTY/actions/runs/47140117539.
- Начальный WPF-интерфейс по-прежнему является каркасом с навигационными заглушками; реальный runtime запуск на Windows ещё не проверен.
- Добавлены `AppDbContextModelSnapshot` и `AppDbContextFactory`; EF Core runtime, SQLite provider, Design и локальный `dotnet-ef` согласованы на версии 10.0.13.
- NuGet Audit блокировал restore из-за уязвимых транзитивных версий 9.0.0; после согласованного обновления пакетов restore и Release build проходят без предупреждений и ошибок.
- Первоначальный ручной snapshot заменён полным EF-generated snapshot (1141 строка) с relational metadata. Временный диагностический step удалён из workflow.
- Windows CI run 47143939849 для commit `d92b802c73346ac915667b3768fddcc84d7a0d49` завершился успешно: Release build — 0 warnings / 0 errors; 11 тестов прошли (3 Domain + 8 Infrastructure); EF CLI сообщил `No changes have been made to the model since the last migration`. Ссылка: https://github.com/cosmlool/AI-REALTY/actions/runs/47143939849.
- Добавлен `DatabaseStartupTests`: проверяет запуск Generic Host, автоматическое применение миграций и доступность SQLite после старта. Первый тестовый прогон обнаружил блокировку файла при cleanup; добавлены явное освобождение Host и `Pooling=False` в тестовом connection string. Повторный Windows CI run 47144651868 для commit `0153336f9fce17eb6b786fd08f70ae513dd90d3e` завершился успешно: Release build — 0 warnings / 0 errors; 12 тестов прошли (3 Domain + 9 Infrastructure); EF CLI подтвердил отсутствие pending model changes. Ссылка: https://github.com/cosmlool/AI-REALTY/actions/runs/47144651868.
- Реальные источники, карта, AI-провайдер, полноценная навигация и установщик ещё не созданы. ListingCollectionService пока обрабатывает только сырые записи от уже зарегистрированного адаптера; нормализация полей, Property deduplication, прямой discovery orchestration и scheduler ещё не реализованы.
- Добавлен ListingCollectionService: выбор адаптера по Source.Code, CollectionRun, in-process per-source semaphore, обработка одной страницы, cursor, сырые Listing и ListingSnapshot, счётчики и статусы ошибок. После исправления тестового fixture Windows CI run 47153060763 для commit 3c947d945b4f0576ae0f7419b6f24b8cd0c31332 завершился success.
- Добавлены NormalizedListingFields, ListingNormalizationResult и ListingPayloadNormalizer. Сервис применяет canonical поля к Listing; невалидный JSON/значения не теряют исходную запись, она сохраняется raw-only с предупреждением. Единицы цены/площади/координат заданы явно и не угадываются. Добавлены тесты нормализатора, сохранения нормализованных полей и ошибки адаптера. Windows CI run 47155581257 для commit d09ebc669d83b124e4359391453d36e3d1f6eeb3 завершился success: Restore, Release Build, Test и EF snapshot check.
- Windows CI runs 47157879352, 47157947442 и 47157959405 для тестов устойчивости ingestion, журнала и checkpoint завершились success.
- Добавлен PropertyDiscoveryService: запускает IPropertyDiscoveryAdapter по Source.Code, создаёт CollectionRun, сохраняет PropertyLead с raw JSON/provenance, обновляет повторы по external ID или URL, проверяет площадь/координаты; не продвигает lead в Property. Добавлены SQLite-тесты и DI-регистрация. Windows CI runs 47159286599, 47159304339, 47159346033, 47159417887 и 47159426191 завершились success.
- Добавлен OwnerDiscoveryService: запускает IOwnerDiscoveryAdapter, сохраняет Contact → OwnerLead → ContactEvidence, сохраняет заявленную роль без подтверждения, выставляет Unverified/Unchecked. Базовый сервис, тесты, DI и архитектура подтверждены Windows CI run 47170147333 (success).
- В ContactEvidence добавлен nullable ExternalRecordId и уникальный частичный индекс (SourceId, ExternalRecordId); создана миграция 20261203200000_AddContactEvidenceExternalRecordId. Миграция также удаляет избыточный одиночный индекс SourceId, так как составной индекс покрывает его префикс. Snapshot и migration BuildTargetModel исправлены по EF-generated diff. OwnerDiscoveryService поддерживает записи только с ExternalRecordId, без URL; fallback — нормализованный HTTP(S) URL. При конфликте ID/URL запись отклоняется. Добавлены тесты external-ID-only повторного получения и уникальности идентификатора. Журнал: запись 023.
- Финальный Windows CI run 47175129533 для commit dbee349486b7adb303af1504f74763f0c0862836 завершился success: Release build; Domain 3/3; Infrastructure 31/31; EF Core snapshot check сообщил `No changes have been made to the model since the last migration`. Ссылка: https://github.com/cosmlool/AI-REALTY/actions/runs/47175129533. Промежуточные CI выявили nullable/compiler ошибки, несоответствие EF snapshot и отсутствие старого индекса в initial SQL; исправления подтверждены финальным прогоном.
- OwnerDiscoveryService теперь оборачивает запись Contact → OwnerLead → ContactEvidence и итоговый статус CollectionRun в одну SQLite-транзакцию; при сбое выполняется rollback, ChangeTracker очищается, статус Failed/Cancelled записывается отдельно. Добавлен тест инъекции ошибки на сохранении evidence; Windows CI для этого изменения ожидается. Discovery contract пока без пагинации и ограничен 100 результатами; OwnerLead пока не привязывается к PropertyLead по одному адресу; блокировка только внутрипроцессная.

## Единый поиск и парсер — требования пользователя

- Требуется один общий универсальный парсер для всех подключаемых источников, а не отдельные парсеры с разной бизнес-логикой. Адаптеры источников получают доступные данные и приводят их к единому входному контракту; общая логика разбора, нормализации и сохранения централизована.
- Каждый результат должен содержать исходную ссылку на объявление/страницу объекта, источник и все остальные доступные сведения. Отсутствующие значения не выдумываются.
- Требуются расширенные комбинируемые фильтры по географии, типу объекта/сделки, цене, площади, характеристикам, источнику, контактам и достоверности.
- Целевые каналы: Авито, Циан, Яндекс Недвижимость, i.moscow, Trade Estate, Арендатор.ру, data.mos.ru, поисковые системы, социальные сети, сайты собственников и управляющих компаний.
- Подключение каждого канала зависит от разрешённого способа получения данных и правил источника; обход авторизации, CAPTCHA, paywall и технических ограничений запрещён.
- Это зафиксированные требования, а не уже реализованные функции.

## Принятый технологический стек MVP

- Язык и платформа: C# / .NET 10 LTS.
- Desktop UI: WPF, архитектурный паттерн MVVM.
- Жизненный цикл приложения, DI, конфигурация, логирование и фоновые задачи: .NET Generic Host и Microsoft.Extensions.Hosting.
- Доступ к данным: Entity Framework Core с SQLite provider.
- HTTP: HttpClient / IHttpClientFactory.
- JSON: System.Text.Json.
- Карта: отдельный WebView2-контейнер; конкретный картографический провайдер и JS-библиотека ещё не выбраны.
- AI: отдельный сервисный интерфейс; поставщик и модель ещё не выбраны.
- Источники: отдельные адаптеры за единым контрактом. Для MVP адаптеры — встроенные модули приложения, не динамически загружаемые плагины.

Выбор .NET 10 LTS сделан вместо .NET 11 STS ради более длинного LTS-цикла. По состоянию на 03.12.2026 Microsoft указывает поддержку .NET 10 до 14.11.2028. WPF — Windows-only UI framework. EF Core имеет официальный SQLite provider. Generic Host предоставляет DI, logging, configuration и IHostedService lifecycle.

## Совместимость и безопасность ОС

Приложение проектируется для Windows 10 22H2 и Windows 11. WebView2 поддерживается на Windows 10 SAC 1709 и новее, поэтому более старые версии Windows 10 не входят в целевую конфигурацию карты.

Важно: обычная поддержка Windows 10 завершилась 14.10.2025. ОС продолжает работать, но для защищённого использования требуется ESU или переход на поддерживаемую редакцию/версию Windows. Совместимость приложения не означает, что сама ОС получает обновления безопасности.

## Логическая архитектура

1. WPF UI / MVVM — представления и пользовательские команды.
2. Application Core — прикладные сценарии и правила.
3. Domain — сущности и бизнес-правила без привязки к UI/сайтам.
4. Infrastructure — SQLite, HTTP, файловые настройки, логирование.
5. Source Adapters — независимые адаптеры источников.
6. Normalization / Deduplication — единая модель, проверка и поиск дублей.
7. AI Service — облачный анализ через отдельный интерфейс.
8. Scheduler — мониторинг с интервалом 5 минут, без пересечения запусков одного источника.
9. Map — WebView2 и отдельный адаптер геоданных.

## Основной поток данных

1. Scheduler создаёт задание сбора.
2. Source Adapter получает доступные объявления с учётом правил источника.
3. Normalizer преобразует запись в общую модель.
4. Deduplication ищет совпадения и обновления.
5. Storage сохраняет объявление и историю изменений.
6. AI Service анализирует выбранные записи по отдельному запросу/очереди.
7. WPF обновляет список, карточку и карту.

## Модель данных MVP

Детальная схема: docs/DATA_MODEL_MVP.md. ADR: docs/adr/ADR-002-DATA-MODEL.md.

Сущности: Source, Listing, Property, PropertyLead, OwnerLead, PropertyContact, ContactEvidence, ListingSnapshot, Contact, DealRequest, DealRequestLocation, ContactListing, AIAnalysis, CollectionRun, PropertyMatchCandidate.

Ключевые правила: Listing отделён от Property; неподтверждённые объекты хранятся как PropertyLead; роли контактов (собственник, представитель, управляющая компания, отдел аренды, арендатор, брокер) различаются; происхождение и проверка контактов фиксируются в ContactEvidence; сомнительные дубли не объединяются автоматически; AI не подтверждает юридическое право собственности; история сохраняется отдельно; деньги/площадь/координаты хранятся масштабированными целыми числами; время — UTC; секреты не хранятся в БД.

## Ограничения проекта

- Не хранить секреты и API-ключи в Git.
- Не обходить авторизацию, CAPTCHA, paywall и технические ограничения источников.
- Перед подключением каждого источника проверять правила использования и доступный способ интеграции.
- Ошибка одного адаптера не должна останавливать остальные.
- Сетевой сбор и AI не должны блокировать UI.
- Не считать планируемые функции реализованными.
- Журнал и контрольная точка должны совпадать с фактическим состоянием кода.

## Нерешённые вопросы

- Политика ротации резервных копий.
- Точный контракт адаптера и правила дедупликации.
- Первый источник объявлений.
- Провайдер карты, геокодирование и условия использования.
- AI-провайдер, модель, лимиты и бюджет.
- Точный состав MVP для клиентов и заявок.
- Упаковка/установка и обновление приложения.
- Политика логирования, ретраев и хранения истории.

## Следующий этап

1. Добавить общую транзакцию для записи Contact → OwnerLead → ContactEvidence и тест rollback при искусственной ошибке.
2. Реализовать SQLite lease для блокировки параллельных процессов.
3. Расширить discovery contracts continuation cursor/next cursor и реализовать безопасную пагинацию с commit/rollback cursor.
4. Продолжить проверку официального набора data.mos.ru: подтвердить актуальный dataset ID, дату обновления, лицензию, API/экспорт, поля и квоты. Не использовать исторические ID 523/1022 без официального подтверждения.
5. После подтверждения условий выбрать первый разрешённый реальный источник и реализовать адаптер. Scheduler с пятиминутным целевым интервалом добавлять только после проверки лимитов источника.


## Подтверждённое завершение этапа 017
- Windows CI run 47355735972 завершился success: Restore, Release Build, Test и Verify EF Core model snapshot — success.
- Межпроцессная SQLite lease подключена к ListingCollection, PropertyDiscovery и OwnerDiscovery; heartbeat, потеря lease и release по OwnerToken реализованы.
- Последнее исправление тестового конструктора — commit 5a74474ef1683f0417351b8fc86a27716b66fa6c.

## Текущее состояние — этап 018: безопасная пагинация discovery
- Discovery adapters возвращают DiscoveryPage<T> с Records, NextCursor, HasMore и Warnings.
- Property Discovery и Owner Discovery передают cursor адаптеру, проверяют страницу и сохраняют данные страницы + cursor + итог CollectionRun в одной SQLite-транзакции.
- Курсоры двух discovery-capabilities независимы от Source.Cursor объявлений и друг от друга; каждый связан с хешем поискового scope.
- При сбое/отмене данные страницы откатываются, cursor не продвигается. После последней страницы cursor очищается.
- Добавлена миграция 20261204150000_AddIndependentDiscoveryCursors и обновлён EF snapshot.
- Добавлены двухстраничные тесты обоих направлений и rollback-тесты для сохранения страницы.
- CI этапа 018 пока не подтверждён; не объявлять этап завершённым до зелёного Windows workflow.

## Следующий шаг
1. Дождаться Windows CI этапа 018 и исправить ошибки, если появятся.
2. Проверить миграцию на SQLite существующей БД через Database.MigrateAsync.
3. Добавить тест сброса cursor при изменении поисковых параметров и проверки повторного cursor.
4. После этого перейти к подключению первого разрешённого реального источника на основании актуальных официальных условий и API.


### Проверка CI этапа 018 — 2026-12-04
- CI run 47364543603 выявил устаревшие сигнатуры двух методов в SourceAdapterCatalogTests.HybridTestAdapter.
- Оба метода обновлены на DiscoveryPage<T> в commit 77d356474e36479c7866fc3f9a6ff1a259cde391.
- Повторный Windows CI run 47364796009 выполняется. Этап не завершён до полного success.
