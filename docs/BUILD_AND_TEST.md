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


## Этап 032 — self-contained Windows x64 publish

- Desktop app публикуется для `win-x64` с .NET runtime внутри (`--self-contained true`) и Windows App SDK Framework рядом с приложением (`WindowsAppSDKSelfContained=true`). Single-file отключён: Windows App SDK native/runtime files должны оставаться отдельными файлами.
- Это убирает необходимость отдельно устанавливать .NET Desktop Runtime и Windows App SDK Runtime для выбранной x64 конфигурации. Это не означает, что приложение проверено на чистой пользовательской Windows машине.
- Для unpackaged desktop app остаётся системная prerequisite: Microsoft Visual C++ Redistributable соответствующей архитектуры. Проверять/устанавливать его следует официальным установщиком Microsoft; не скачивать DLL отдельно.
- Windows CI публикует артефакт `AI-REALTY-win-x64-self-contained` на 14 дней и проверяет наличие EXE, runtimeconfig, deps manifest и набора publish-файлов.
- Сборка выполняется на Windows runner. CI проверяет состав публикации, но не запускает интерактивный WPF UI и не проверяет реальный toast click/COM activation.
- Официальные основания: [Windows App SDK deployment overview](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/deploy-overview), [self-contained deployment](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps), [unpackaged app prerequisites](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/deploy-unpackaged-apps), [Windows App SDK downloads](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/downloads).

### Ручная проверка на чистой машине
1. Использовать Windows 10 22H2 x64 или Windows 11 x64 с актуальными обновлениями.
2. Установить Microsoft Visual C++ Redistributable x64 из официального источника Microsoft, если он ещё не установлен.
3. Распаковать CI artifact целиком в обычную пользовательскую папку (не запускать EXE отдельно от соседних файлов).
4. Запустить EXE, проверить создание SQLite в `%LOCALAPPDATA%\\AI-REALTY` и отсутствие ошибки старта.
5. В настройках уведомлений отправить тестовое уведомление.
6. Создать/использовать предложение с будущим просмотром, дождаться уведомления и нажать его при работающем приложении: должна открыться нужная заявка и выбранное предложение.
7. Полностью закрыть приложение, повторить сценарий с новым уведомлением: проверить cold-start и тот же переход.
8. Повторить на Windows 10 и Windows 11 отдельно; записать версию ОС, архитектуру, результат, ошибки и наличие VC++ Redistributable.

### Ограничения
- Подготовка self-contained артефакта не заменяет фактическую проверку на чистой Windows 10/11. До неё холодная COM-активация и системный toast остаются неподтверждёнными.
- Целевой артефакт этапа — x64. ARM64/x86 не публикуются.
- Пользовательские данные и SQLite не входят в publish artifact.


### Этап 032 — CI-публикация self-contained Windows x64 (2026-12-06)
- Финальная автоматическая проверка: [workflow run 47570631052](https://github.com/cosmlool/AI-REALTY/actions/runs/47570631052), commit `45544e00f77f5d8cbde89346a5e3cda16bd776ef`.
- Все шаги прошли: Restore, Release Build, Test, EF Core model snapshot, self-contained Publish, Verify publish output, Upload artifact.
- Артефакт `AI-REALTY-win-x64-self-contained`: 128,464,373 bytes; archive SHA-256 `c6e57472ee81d48021e3b8ca2fb0d310af7897da9980c7e465053c5e175ccf36`; срок хранения до 2026-12-19 21:22:24 UTC.
- Workflow проверяет EXE, runtimeconfig, deps manifest и файлы `hostfxr.dll`, `hostpolicy.dll`, `coreclr.dll`, `System.Private.CoreLib.dll`; создаёт `publish-manifest.tsv` с путями, размерами и SHA-256.
- Артефакт скачивается со страницы workflow run, раздел Artifacts. Распаковывать нужно целиком, не переносить один EXE отдельно от остальных файлов.

### Результаты ручного тестирования — ещё не выполнены
- CI не является проверкой интерактивного WPF-приложения. На чистых Windows 10 22H2 x64 и Windows 11 x64 требуется выполнить шаги раздела «Ручная проверка на чистой машине» выше.
- До ручного smoke-test не подтверждены запуск UI, инициализация SQLite, тестовый Windows toast, переход в правильную заявку по нажатию и cold-start после закрытия приложения.
- Этап 032 остаётся открытым до внесения реальных результатов этих проверок.


## Ручная проверка навигации — этап 033

После установки новой сборки проверить: Единый поиск; Объявления и объекты; Прямой поиск объектов; Собственники и контакты; Карта; Клиенты; Заявки; Календарь; Уведомления; Источники. Проверить, что окна открываются, данные загружаются, карточка записи доступна там, где она предусмотрена, клиент сохраняется, а длинные подписи и кнопки не обрезаются при обычном размере и развёрнутом окне. Отдельно помнить: карта до подключения провайдера работает в режиме списка записей с реальными координатами.


## Этап 033 — проверка навигации

Windows CI run 47653647091 обнаружил CS9307 в EF expression trees из-за именованных аргументов конструктора DTO. Исправление внесено в WorkspaceSectionWindow.xaml.cs: EF-проекции используют позиционные аргументы. Повторный CI должен подтвердить Release build, tests, EF snapshot и self-contained publish. После сборки вручную проверить все пункты навигации и переносы кнопок/подписей на пользовательском ПК.


### Этап 033 — навигация и исправление компоновки (2026-12-06)

- Исправление кода: commit `c5aa07f5450c7f547abbcca88228f1a43e354ecc`.
- Успешный Windows CI: [47659384482](https://github.com/cosmlool/AI-REALTY/actions/runs/47659384482).
- Restore, Release Build (0 warnings / 0 errors), Domain 3/3, Infrastructure 63/63, total 66/66, EF snapshot check, self-contained win-x64 publish, verification и artifact upload — success.
- Artifact `AI-REALTY-win-x64-self-contained`: 128,479,940 bytes; ID `15992335529`; expires 2026-12-20 14:13:48 UTC.
- [Прямая ссылка на ZIP через GitHub API](https://api.github.com/repos/cosmlool/AI-REALTY/actions/artifacts/15992335529/zip). Для скачивания может потребоваться вход в GitHub. Альтернативно: [страница workflow run](https://github.com/cosmlool/AI-REALTY/actions/runs/47659384482), блок Artifacts.
- Повторная ручная проверка пользовательской навигации и компоновки ещё не выполнена. Не закрывать этап 033 до обратной связи.


## Этап 034 — интерактивная карта и WebView2

- WPF WebView2 подключён через `Microsoft.Web.WebView2` 1.0.4370.26. При совместном использовании Windows App SDK требуется `WebView2EnableCsWinRTProjection=false`, чтобы WPF control был доступен XAML-компилятору.
- `map.html` копируется в publish output; Windows CI run [47660296644](https://github.com/cosmlool/AI-REALTY/actions/runs/47660296644) подтвердил build, tests, EF snapshot и self-contained publish. Release Build: 0 warnings / 0 errors; 66/66 тестов; snapshot clean.
- Artifact `AI-REALTY-win-x64-self-contained`: 128,488,001 bytes, ID `15991819457`, SHA-256 `79b6b8069ebda9b86f738d19f879af64e2e97603dade956d73df56d666365eb5`; expires 2026-12-20 14:22:40 UTC.
- Для запуска интерактивной карты требуется Microsoft Edge WebView2 Runtime и интернет. WebView2 Runtime не включён в self-contained app artifact. Установить Evergreen Runtime из официального Microsoft distribution, если он отсутствует.
- Ручная проверка: открыть «Карта» → «Открыть интерактивную карту»; проверить тайлы, маркеры, popup и открытие исходной ссылки. Если записей с координатами нет, карта должна показать понятное пустое состояние. Без WebView2 Runtime таблица координат остаётся доступна.
- Карта использует OpenStreetMap standard tiles: видимая атрибуция обязательна; только интерактивная загрузка тайлов в просматриваемой области, без bulk download/prefetch/offline. Сервис best-effort без SLA.


## Этап 035 — проверка публичного feed ГИС Торги

- В Integrations добавлен адаптер `GisTorgiPublicFeedAdapter`; он запрашивает статический JSON feed без API-ключа и передаёт записи через общий нормализатор и ListingCollectionService.
- В Desktop зарегистрирован `TorgiPublicFeedSyncHostedService`: после применения миграций создаёт Source и импортирует страницы; далее обновляет источник по интервалу 21 600 секунд.
- Автотесты `GisTorgiPublicFeedAdapterTests` проверяют нормализацию полей, исходную ссылку, фильтры, cursor и смену версии snapshot.
- После успешного CI на Windows проверить: приложение запустилось; в «Источники данных» появился «ГИС Торги — открытая выгрузка»; в «Объявления и объекты» появились лоты с ссылками на torgi.gov.ru; повторный запуск не создаёт дубликаты; в CollectionRun видны успешные страницы.
- В первой версии импортируются только active commercial/parking lots по Москве и МО. Публичный feed не является источником частных собственников, не содержит гарантированно координат/площади для каждого лота и может быть неполным.
- Сборка/CI не заменяет проверку условий дальнейшего коммерческого распространения данных: у feed не обнаружена отдельная явная лицензия на нормализованную копию. Сохранять атрибуцию и первичные ссылки.


### Этап 035 — результат Windows CI
- Финальный run: [47662884779](https://github.com/cosmlool/AI-REALTY/actions/runs/47662884779), commit `25fee07e03f714c6bc01fd3542f20a359b4e3124`.
- Release Build: 0 warnings / 0 errors; Domain 3/3; Infrastructure 67/67; total 70/70; EF Core snapshot check: no pending model changes.
- Self-contained win-x64 publish, проверка publish output и upload artifact прошли.
- Артефакт: `AI-REALTY-win-x64-self-contained`, 128,548,543 bytes; ID `15993412452`; SHA-256 `3e7a2b3957b5259e664d689733c0b5a74c08630576f87b409069dffcb6e310ec`; expires 2026-12-20 14:48:29 UTC.
- Ручная проверка остаётся: запустить обновлённую сборку на Windows, убедиться, что источник появился в «Источники данных», а лоты — в «Объявления и объекты», проверить исходные ссылки и отсутствие дублей после повторного запуска.


## Ручная проверка импорта OpenStreetMap

Сборка, включающая общий OSM property-discovery adapter: [GitHub Actions run 48413118344](https://github.com/cosmlool/AI-REALTY/actions/runs/48413118344), artifact `AI-REALTY-win-x64-self-contained`, ID `16337049680`.

1. Скачайте весь ZIP-артефакт и распакуйте в отдельную папку. Не запускайте EXE из архива.
2. Запустите `AIRealty.Desktop.exe`.
3. Откройте раздел «Прямой поиск объектов».
4. Нажмите «Импортировать OpenStreetMap». Первый запуск скачивает полный региональный PBF и checksum; затем scanner строит точные административные полигоны и импортирует найденные элементы страницами.
5. Не закрывайте приложение до завершения. Нужны интернет и свободное место под PBF, временный SQLite staging и локальную БД.
6. Проверьте, что записи появились в прямом поиске как потенциальные объекты, с исходной ссылкой на OSM и координатами; откройте несколько карточек.
7. Откройте карту и проверьте, что объекты с координатами отображаются.
8. Повторите импорт: существующие записи должны обновляться/считаться неизменёнными, а не создавать дубли.
9. Если импорт завершился ошибкой административной геометрии, сохраните текст ошибки. Не подменяйте границы прямоугольным bbox и не считайте частичный импорт успешным.

Данные OpenStreetMap — географические зацепки, а не доказательство права собственности или доступности объекта для аренды/продажи. Соблюдайте ODbL 1.0 и attribution OpenStreetMap contributors.


## Проверка дискового OSM snapshot (этап 042)

После сборки с этапом 042:
1. Запустите импорт OSM. Во время сканирования в `%LOCALAPPDATA%\\AI-REALTY\\OpenStreetMap` создаётся временная SQLite база snapshot.
2. После успешного завершения появляется файл `features-{Geofabrik-MD5}.sqlite`. Незавершённые файлы с суффиксом `.building` не должны оставаться.
3. Повторный запуск приложения с тем же PBF должен использовать готовый snapshot и не сканировать PBF заново.
4. При смене Geofabrik checksum должен быть создан отдельный snapshot с новым checksum.
5. Импорт должен читать данные порциями до 100 записей; частичный snapshot после отмены/ошибки не должен использоваться.


## Этап 043 — проверка прогресса и отмены OSM-импорта

Сборка с этапом 043: https://github.com/cosmlool/AI-REALTY/actions/runs/48418166272, artifact AI-REALTY-win-x64-self-contained, ID 16340233985.

Проверить на Windows:
1. Открыть «Прямой поиск объектов» и запустить импорт OpenStreetMap.
2. Если PBF отсутствует/устарел, проверить движение счётчика байтов и процент загрузки. Если Content-Length неизвестен, отображается фаза без фиктивного процента.
3. Во время скачивания нажать «Отменить импорт». Проверить, что временный файл .download удалён, прежняя валидная PBF (если была) не повреждена.
4. Повторно запустить импорт и дождаться сканирования. Проверить сообщения о проходах, индексированных узлах и найденных объектах.
5. Во время сканирования нажать «Отменить импорт». Проверить, что временный .building snapshot удалён и финальный features-{md5}.sqlite не создан из частичных данных.
6. Повторить импорт без отмены. После построения snapshot проверить, что PropertyLead сохраняются порциями до 100, UI остаётся отзывчивым.
7. Если отмена происходит после сохранения нескольких страниц, убедиться, что committed страницы остались, текущая страница откатилась и повторный запуск продолжил с последнего сохранённого cursor.
8. После завершения проверить количество PropertyLead, исходные OSM ссылки, координаты и отображение объектов на карте.

Автоматический тест CancellationDuringPopulationRemovesPartialSnapshot входит в Windows CI. Ручная проверка реального HTTP/PBF cancellation и UI resume остаётся обязательной.


## Этап 044 — повторный импорт без перезапуска приложения

Проверить после сборки этапа 044:
1. Выполнить импорт OSM до конца, не закрывая AI-REALTY.
2. Запустить импорт повторно. Адаптер должен заново запросить Geofabrik checksum, но при неизменном checksum использовать готовый `features-{md5}.sqlite` без повторного полного сканирования.
3. Если Geofabrik выпустил новую checksum, должен быть выбран новый snapshot и построен новый cache-файл; старый snapshot не удаляется автоматически.
4. Убедиться, что пагинация внутри одного запуска не сбрасывает snapshot между страницами.
5. Проверить, что повторный импорт не создаёт дубли PropertyLead.

CI для кода: https://github.com/cosmlool/AI-REALTY/actions/runs/48419354542 (на момент добавления инструкции выполняется). Фактический запуск на реальном PBF остаётся обязательным.


## Этап 045 — диагностика границ OSM

После попытки импорта проверьте файл %LOCALAPPDATA%\\AI-REALTY\\OpenStreetMap\\scan-work\\boundary-diagnostics-latest.json. Он создаётся и при неудачном сканировании. В нём должны быть relation IDs для RU-MOW/RU-MOS, состав членов, число outer/inner ways, closed/unclosed rings, пропущенные координаты boundary nodes, число staged candidates и текст ошибки. Не считать импорт успешным, если отчёт содержит failure или отсутствует одна из двух целевых границ. Диагностический файл может содержать локальный путь к PBF; не публикуйте его без необходимости.


## Этап 046 — вложенные relations

Проверить в CI: Release Build, полный набор тестов, EF Core model snapshot, self-contained win-x64 publish, verify publish output и upload artifact. После CI обязательно выполнить импорт актуального Geofabrik PBF. Диагностический JSON должен содержать expandedNestedRelations для каждой целевой границы; проверить отсутствие циклов, незамкнутых колец и missing boundary node coordinates.


## Диагностика OpenStreetMap на пользовательском компьютере

В разделе «Прямой поиск объектов» нажмите «Открыть отчёт OSM». Отчёт `boundary-diagnostics-latest.json` создаётся после запуска импорта, в том числе при ошибке сканирования, по пути:

`%LOCALAPPDATA%\\AI-REALTY\\OpenStreetMap\\scan-work\\boundary-diagnostics-latest.json`

Если файла ещё нет, приложение откроет папку диагностики. Сначала запустите «Импортировать OpenStreetMap», дождитесь завершения или ошибки, затем откройте отчёт и передайте JSON для анализа. Отчёт содержит фактические relation IDs, состав members, outer/inner rings, незамкнутые сегменты, отсутствующие координаты и счётчики сканирования. Не передавайте PBF целиком.


## Этап 047 — результат CI и ручная проверка

Windows CI run 48564315082: Restore, Release Build, Test, EF Core snapshot, self-contained win-x64 publish, verify и upload успешны. Тесты: Domain 3/3, Infrastructure 107/107, всего 110/110; Build 0 warnings / 0 errors. Артефакт ID `16414612188`, SHA-256 `3fa4f6ce1ee0da6e8f83a80791d4a9dab3629ee302092f71b59491202ca2a521`.

Ручной smoke test: скачайте и распакуйте весь архив, запустите `AIRealty.Desktop.exe`, откройте «Прямой поиск объектов», запустите «Импортировать OpenStreetMap» и дождитесь завершения/ошибки. Затем нажмите «Открыть отчёт OSM» и передайте только `boundary-diagnostics-latest.json` для анализа (PBF целиком не нужен). Проверяются обе административные границы RU-MOW/RU-MOS, вложенные relation members, closed/unclosed rings, отсутствующие координаты, число staged/emitted features и число PropertyLead. Пока этот шаг не выполнен, корректность импорта реальной выгрузки не подтверждена.


## Этап 048 — проверка OSM адресов и footprint area

Автоматические тесты проверяют:
- извлечение addr:full с приоритетом над составным адресом;
- сборку адреса из addr:street и addr:housenumber;
- извлечение addr:state, addr:city, addr:suburb / district;
- отсутствие выдуманных полей при неполных/невалидных payload;
- расчёт ориентировочной площади замкнутого way-полигона и отказ для открытого, вырожденного или невалидного контура.

При ручной проверке помните: ApproxAreaHundredthsSqm из OSM — footprint геометрии, а не площадь помещений/GLA/NLA. Для точных площадей использовать сведения объявлений или документы, сохраняя происхождение поля. Address поля появляются только если их явно размечали участники OSM.

Кодовый commit: 18a643038faf1d8a1d2f455323b2a12c73c369cd; Windows CI ещё выполняется.
