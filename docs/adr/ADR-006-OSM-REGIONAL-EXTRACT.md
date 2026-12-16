# ADR-006: Полная региональная выгрузка OpenStreetMap для поиска объектов

- Статус: принято; OSM подключён к прямому поиску через общий PropertyDiscoveryService. Реальный импорт текущего PBF ещё не проверен.
- Дата: 2026-12-10.

## Контекст

AI-REALTY должен находить физические коммерческие объекты, даже если на них нет объявлений. Пользователь уточнил, что производительность компьютера не является ограничением. Geofabrik публикует ежедневный PBF-экстракт Центрального федерального округа; на момент проверки размер около 849 MB: https://download.geofabrik.de/russia/central-fed-district/index.html.

Данные распространяются по Open Database License 1.0. Требуются атрибуция OpenStreetMap и соблюдение share-alike для производной базы: https://www.geofabrik.de/en/data/download.html. OsmSharp — .NET библиотека потокового чтения PBF, лицензия MIT: https://github.com/OsmSharp/core.

## Решение

1. Использовать публичный региональный PBF-экстракт Geofabrik, не Overpass API и не массовые запросы к публичным серверам.
2. Загружать PBF потоково в локальный каталог приложения; не держать весь файл в RAM.
3. Читать PBF через OsmSharp. Для связей way→node использовать временный локальный индекс координат на диске.
4. Извлекать коммерческие, офисные, торговые, складские и промышленные здания/POI по явному allowlist тегов.
5. До импорта определить точные административные полигоны Москвы и Московской области. Один прямоугольный bbox недостаточен, поскольку экстракт покрывает весь ЦФО.
6. Сохранять OSM type/id, исходную ссылку https://www.openstreetmap.org/{type}/{id}, дату snapshot и исходные tags.
7. Сохранять записи через существующий PropertyDiscoveryService как PropertyLead; не создавать отдельную бизнес-логику нормализации.
8. Не собирать contributor usernames/user IDs и не использовать OSM для установления личности владельцев.
9. Проверять HTTP metadata/checksum, повторно не скачивать неизменившийся файл. Полное обновление — не чаще раза в сутки.
10. Показывать дату snapshot и атрибуцию OSM в UI. Соблюдать ODbL attribution/share-alike.

## Этап 036 — реализация

- Пакет: OsmSharp 7.0.0-pre028 (MIT). Выбрана актуальная линия 7.x, поскольку стабильная 6.2.0 опубликована в 2019 году; prerelease изолирован внутри Integrations и должен пройти Windows CI. SQLite node index использует Microsoft.Data.Sqlite 10.0.13.
- URL: https://download.geofabrik.de/russia/central-fed-district-latest.osm.pbf
- Хранение PBF и временного индекса — в LocalApplicationData, вне Git.
- Pipeline: download → verify → extract administrative boundaries → build node-coordinate index → stream tagged nodes/ways → exact region polygon filter → PropertyDiscoveryRecord → paged persistence.
- Тесты: релевантные/нерелевантные теги, node, way centroid, административная фильтрация, стабильный ID/URL, cursor, повторный импорт, отмена и повреждённый PBF.
- Запуск — ручное действие пользователя/настройка источника; не блокировать старт приложения загрузкой 849 MB.

## Ограничения

- OSM неполон и поддерживается сообществом; отсутствие объекта ничего не доказывает.
- Теги могут быть неполными/устаревшими. Не угадывать отсутствующие значения.
- OSM не является реестром собственников и не подтверждает доступность объекта для сделки.
- Экстракт ЦФО шире целевой географии; административная фильтрация обязательна.
- Производная база должна соблюдать ODbL. Публичный tile server не использовать для выгрузки данных.


## Текущий статус реализации (2026-12-16)

- Реализован checksum-проверяемый потоковый PBF downloader.
- Реализован двухпроходный scanner с временным SQLite индексом node coordinates и классификацией коммерческих объектов.
- Реализованы базовые компоненты сборки outer/inner rings из OSM way fragments и point-in-polygon.
- Административные relations RU-MOW/RU-MOS, вложенные relation members, exact polygon filter, PropertyDiscoveryService persistence и UI импорта реализованы. Фактическая совместимость с актуальной Geofabrik выгрузкой остаётся не подтверждена до реального запуска.


## Этап 040 — извлечение целевой географии

- Scanner извлекает только administrative relations `boundary=administrative`, `admin_level=4` для `RU-MOW` и `RU-MOS` (или точные имена при отсутствии ISO).
- Node coordinates, relation members, boundary way node references и промежуточные кандидаты хранятся в локальной временной SQLite staging базе; полный PBF и полный набор геометрий не держатся в памяти.
- Сначала валидируются оба административных полигона; только затем staged commercial features проверяются по polygon inclusion с учётом inner rings.
- Текущая реализация поддерживает прямые way members outer/inner. Вложенные relation members требуют отдельного расширения; при неполной границе импорт завершается ошибкой, а не переключается на приблизительный bbox.


## Статус реализации (этап 041)

- Geofabrik PBF downloader, disk-backed scanner, administrative boundary selector/geometry и polygon filter реализованы.
- `OpenStreetMapPropertyDiscoveryAdapter` реализует общий `IPropertyDiscoveryAdapter`; результаты проходят через общий `PropertyDiscoveryService` и сохраняются как `PropertyLead`.
- Добавлена ручная кнопка импорта в «Прямом поиске объектов»; нет автозагрузки большого PBF при старте.
- Windows CI run 48413118344: Build 0 warnings/errors, tests 98/98, EF snapshot clean, self-contained win-x64 publish successful.
- Ручная проверка на реальном текущем Geofabrik PBF остаётся обязательной. Nested relation members пока не поддерживаются; incomplete boundaries cause a hard failure, never bbox fallback.


## Этап 042 — хранение результатов сканирования

Результаты PBF scan не должны полностью размещаться в RAM. Реализован checksum-addressed SQLite snapshot:
- scanner callback пишет записи в временную SQLite базу;
- checksum и count фиксируются только после успешного завершения scan;
- готовый файл атомарно продвигается в `features-{md5}.sqlite`;
- страницы читаются keyset pagination по sequence, максимум 100;
- неудачный/отменённый scan не создаёт финальный snapshot;
- смена Geofabrik checksum приводит к новому снимку.

Код commit `84b4d03b37272bba74c0d11010913f0168a111a6`; Windows CI run `48414343303` pending at documentation time. Actual user-side PBF import remains open.


## Диагностика фактических административных relations (stage 045)

Scanner writes a local JSON diagnostic report to %LOCALAPPDATA%\\AI-REALTY\\OpenStreetMap\\scan-work\\boundary-diagnostics-latest.json on success or failure. It records relation IDs, ISO/name tags, member type/role counts, direct outer/inner ways, nested relation count, ring closure counts, missing node coordinates, staged candidate count and failure details. This report is evidence for adapting the parser to the current extract; it does not permit approximate geographic fallback. Stage 045 code commit: b06b62461e5846cd1786e5e5259a67a8e0a4ff8a; CI pending.


## Вложенные administrative relations (этап 046)

Для PBF, где целевые administrative boundary relations содержат вложенные relation members, scanner сохраняет relation edges в SQLite и раскрывает их до набора boundary ways. Роли outer/inner наследуются по вложенной структуре, явная роль дочернего member имеет приоритет. Обход ограничен branch path и visited set для защиты от циклов. Нецелевые роли без наследуемой outer/inner роли не включаются. Реальная совместимость с текущим Geofabrik extract остаётся открытой до фактического импорта; приближённая география не используется.


## Этап 048 — адрес и площадь

- OSM way payload теперь содержит geometry_area_m2 — приблизительную площадь footprint замкнутого контура.
- Adapter извлекает явные addr:* теги и передаёт адрес, регион, город, район и площадь в PropertyLead через общий контракт.
- Отсутствующие значения не восстанавливаются по координатам. Площадь не трактуется как внутренняя/арендная площадь.
- Кодовый commit: 18a643038faf1d8a1d2f455323b2a12c73c369cd; CI ожидается. Реальный PBF import остаётся открытым.
