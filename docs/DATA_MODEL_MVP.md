# Модель данных AI-REALTY — MVP

Дата: 2026-12-03
Статус: проектное решение для первой реализации; миграции и код ещё не созданы.

## 1. Назначение и правила

Модель поддерживает сбор объявлений о коммерческой недвижимости из нескольких источников, историю изменений, связь объявлений с физическими объектами, клиентов, заявки и версии AI-анализа.

1. Listing — конкретное объявление на конкретном источнике. Property — физический объект недвижимости. У одного Property может быть несколько Listing; Listing может пока не иметь подтверждённого Property.
2. Сомнительные дубли автоматически не объединяются. Система предлагает кандидатов, а связь с общим Property подтверждается пользователем или однозначным внешним идентификатором по отдельно утверждённому правилу.
3. Исходные данные сохраняются отдельно от нормализованных полей. Listing хранит источник, внешний ID, URL и JSON последнего получения.
4. Существенные изменения записываются в ListingSnapshot. AIAnalysis также хранится отдельными версиями.
5. Все timestamps хранятся в UTC. Локальное время применяется только при отображении.
6. Деньги — целые числа минимальных единиц валюты плюс ISO 4217 currency code. Для RUB это копейки; дробность зависит от валюты.
7. Площадь — целое число в сотых долях м². Например, 125,75 м² хранится как 12575.
8. Координаты — целые микроградусы (значение градусов умножить на 1 000 000).
9. Enum-коды хранятся строками, а не порядковыми числами.
10. Основные записи обычно архивируются, а не физически удаляются. Внешние ключи по умолчанию Restrict/NoAction.
11. Секреты и API-ключи не хранятся в Source config, SQLite или Git. Защищённое хранилище будет выбрано до реальных интеграций.

## 2. Таблицы

### Source — внешний источник данных

- Id: INTEGER PK.
- Code: TEXT, NOT NULL, UNIQUE — стабильный ключ адаптера.
- DisplayName: TEXT, NOT NULL.
- AdapterKind: TEXT, NOT NULL — Listing / PropertyDiscovery / OwnerDiscovery / Hybrid / Manual. Hybrid допускает несколько возможностей; конкретные интерфейсы регистрируются в DI.
- SourceCategory: TEXT, NOT NULL — ListingPortal / BusinessCenter / PropertyOwnerWebsite / ManagementCompany / PublicRegistry / BusinessDirectory / MapCatalog / Other.
- IsEnabled: INTEGER bool, NOT NULL.
- PollIntervalSeconds: INTEGER, NOT NULL, CHECK > 0; общее целевое значение по умолчанию 300.
- ConfigurationJson: TEXT, NULL — только несекретные параметры.
- Cursor: TEXT, NULL — непрозрачный курсор адаптера.
- LastAttemptUtc, LastSuccessUtc: TEXT, NULL.
- CreatedUtc, UpdatedUtc: TEXT, NOT NULL.

### Listing — объявление на источнике

- Id: INTEGER PK; SourceId: INTEGER FK Source, NOT NULL.
- ExternalId: TEXT, NULL; SourceUrl: TEXT, NULL; NormalizedUrl: TEXT, NULL.
- PropertyId: INTEGER FK Property, NULL — только после подтверждения связи.
- Title, Description: TEXT, NULL.
- DealType: TEXT, NULL — Lease / Sale / Unknown.
- PropertyType: TEXT, NULL — нормализованный тип.
- ListingStatus: TEXT, NOT NULL — Active / Inactive / Removed / Unknown.
- PriceMinor: INTEGER, NULL; CurrencyCode: TEXT, NULL; PricePeriod: TEXT, NULL — Month / Year / Total / Unknown.
- AreaHundredthsSqm: INTEGER, NULL.
- Floor: TEXT, NULL (возможны значения «цоколь», «антресоль»); FloorsTotal: INTEGER, NULL.
- AddressText, Region, City, District: TEXT, NULL.
- LatitudeE6, LongitudeE6: INTEGER, NULL.
- PublishedUtc, SourceUpdatedUtc: TEXT, NULL.
- FirstSeenUtc, LastSeenUtc: TEXT, NOT NULL.
- RawPayloadJson, ContentHash: TEXT, NULL.
- CreatedUtc, UpdatedUtc: TEXT, NOT NULL; IsArchived: INTEGER bool, NOT NULL.

Индексы: (SourceId, ListingStatus), PropertyId, (DealType, PropertyType), PriceMinor, AreaHundredthsSqm. Уникальность внешнего ID: UNIQUE(SourceId, ExternalId) WHERE ExternalId IS NOT NULL. Уникальность URL включать только для источников, где URL действительно уникален: UNIQUE(SourceId, NormalizedUrl) WHERE NormalizedUrl IS NOT NULL. Цена и площадь неотрицательные. Удаление Source и Property при наличии объявлений запрещено.

Цена, площадь, адрес и описание относятся к объявлению, а не автоматически к физическому объекту: разные источники могут содержать конфликтующие данные.

### Property — физический объект

- Id: INTEGER PK.
- DisplayName, PropertyType, AddressText, Region, City, District: TEXT, NULL.
- LatitudeE6, LongitudeE6: INTEGER, NULL.
- TotalAreaHundredthsSqm: INTEGER, NULL.
- Notes: TEXT, NULL.
- CreatedUtc, UpdatedUtc: TEXT, NOT NULL; IsArchived: INTEGER bool, NOT NULL.

Не вводить уникальность по адресу: разные помещения могут иметь один адрес. Общие характеристики заполняются после проверки; конфликтующие значения остаются в Listing.

### ListingSnapshot — история изменений объявления

- Id: INTEGER PK; ListingId: INTEGER FK Listing, NOT NULL.
- CollectionRunId: INTEGER FK CollectionRun, NULL.
- ObservedUtc: TEXT, NOT NULL.
- ListingStatus: TEXT, NOT NULL.
- PriceMinor: INTEGER, NULL; CurrencyCode, PricePeriod: TEXT, NULL.
- AreaHundredthsSqm: INTEGER, NULL.
- Title, Description, AddressText, ContentHash, SnapshotJson: TEXT, NULL.

Создавать начальный snapshot при первом сохранении Listing. Далее — только при изменении отслеживаемых полей, а не при каждом опросе. Индексы: (ListingId, ObservedUtc DESC), CollectionRunId. История не редактируется обычным интерфейсом. Удаление Listing при наличии snapshots запрещено. При удалении диагностического CollectionRun допускается SetNull для CollectionRunId.

### Contact — клиент или контакт

- Id: INTEGER PK.
- DisplayName: TEXT, NOT NULL.
- CompanyName, Phone, NormalizedPhone, Email, NormalizedEmail: TEXT, NULL.
- ContactType: TEXT, NOT NULL — Person / Company / Unknown.
- Notes: TEXT, NULL.
- CreatedUtc, UpdatedUtc: TEXT, NOT NULL; IsArchived: INTEGER bool, NOT NULL.

Индексы по NormalizedPhone, NormalizedEmail и DisplayName. Телефон/email не уникальны: они могут быть общими для офиса или семьи.

### DealRequest — потребность клиента

- Id: INTEGER PK; ContactId: INTEGER FK Contact, NOT NULL.
- Title: TEXT, NOT NULL.
- DealType: TEXT, NOT NULL — Lease / Sale.
- PropertyType: TEXT, NULL.
- BudgetMinMinor, BudgetMaxMinor: INTEGER, NULL.
- CurrencyCode, PricePeriod: TEXT, NULL.
- AreaMinHundredthsSqm, AreaMaxHundredthsSqm: INTEGER, NULL.
- RequirementsText: TEXT, NULL.
- Status: TEXT, NOT NULL — Active / Paused / Closed / Cancelled.
- Priority: TEXT, NOT NULL — Low / Normal / High.
- CreatedUtc, UpdatedUtc: TEXT, NOT NULL; IsArchived: INTEGER bool, NOT NULL.

Если заданы обе границы бюджета или площади, минимум не должен превышать максимум. География вынесена в отдельную таблицу, так как одна заявка может охватывать несколько районов.

### DealRequestLocation — география заявки

- Id: INTEGER PK; DealRequestId: INTEGER FK DealRequest, NOT NULL.
- MatchMode: TEXT, NOT NULL — Include / Exclude.
- Region, City, District, Locality, AddressText: TEXT, NULL.
- CenterLatitudeE6, CenterLongitudeE6, RadiusMeters: INTEGER, NULL.
- CreatedUtc: TEXT, NOT NULL.

Для MVP это структурированные текстовые поля и необязательная окружность, а не GIS-полигоны. Индекс DealRequestId.

### ContactListing — связь контакта с объявлением

- Id: INTEGER PK.
- ContactId: INTEGER FK Contact, NOT NULL.
- ListingId: INTEGER FK Listing, NOT NULL.
- DealRequestId: INTEGER FK DealRequest, NULL.
- RelationshipType: TEXT, NOT NULL — Presented / Interested / Rejected / Viewing / Offer / Other.
- Status: TEXT, NOT NULL — Active / Completed / Cancelled.
- Notes: TEXT, NULL.
- CreatedUtc, UpdatedUtc: TEXT, NOT NULL.

Связь фиксирует контекст работы с объявлением. Для полноценной истории повторных показов позднее можно выделить ContactListingActivity. Не полагаться на UNIQUE с nullable DealRequestId без проверки семантики NULL в SQLite; уникальность и повторные взаимодействия уточнить в реализации.

### AIAnalysis — версия AI-анализа

- Id: INTEGER PK; ListingId: INTEGER FK Listing, NOT NULL.
- ProviderKey: TEXT, NOT NULL; ModelKey: TEXT, NULL.
- PromptVersion, OutputSchemaVersion: TEXT, NOT NULL.
- Status: TEXT, NOT NULL — Queued / Running / Succeeded / Failed.
- InputHash: TEXT, NOT NULL.
- Summary, ResultJson, ErrorCode, ErrorMessage: TEXT, NULL.
- TokensInput, TokensOutput: INTEGER, NULL.
- CostMinor: INTEGER, NULL; CostCurrencyCode: TEXT, NULL.
- RequestedUtc: TEXT, NOT NULL; CompletedUtc: TEXT, NULL.

Индексы (ListingId, RequestedUtc DESC) и Status. Не делать ListingId уникальным: повторный анализ с другой моделью, промптом или входными данными должен сохраняться. Ошибки не должны содержать секреты.

### CollectionRun — запуск сбора одного источника

- Id: INTEGER PK; SourceId: INTEGER FK Source, NOT NULL.
- StartedUtc: TEXT, NOT NULL; CompletedUtc: TEXT, NULL.
- Status: TEXT, NOT NULL — Running / Succeeded / Partial / Failed / Cancelled.
- ItemsReceived, ItemsCreated, ItemsUpdated, ItemsUnchanged, ItemsRejected: INTEGER, NOT NULL.
- ErrorSummary, ContinuationCursor: TEXT, NULL.

Индексы (SourceId, StartedUtc DESC) и Status. Один источник не должен иметь одновременно несколько активных запусков; это обеспечивает Application orchestration/lock.

### PropertyMatchCandidate — кандидат на совпадение объявлений

- Id: INTEGER PK.
- ListingIdA, ListingIdB: INTEGER FK Listing, NOT NULL.
- MatchScore: INTEGER, NULL — шкала 0–1000, не вероятность.
- MatchReasonsJson: TEXT, NULL.
- Status: TEXT, NOT NULL — Pending / Confirmed / Rejected.
- ReviewedUtc: TEXT, NULL; CreatedUtc: TEXT, NOT NULL.

CHECK ListingIdA < ListingIdB; UNIQUE(ListingIdA, ListingIdB); MatchScore в диапазоне 0–1000. Кандидат не означает автоматическое слияние. После подтверждения объявления связываются с Property.



### PropertyLead — найденный, но ещё не подтверждённый объект

Отдельная сущность для зданий и помещений, обнаруженных вне объявлений. Не создавать сразу Property из неподтверждённой записи.

- Id: INTEGER PK.
- SourceId: INTEGER FK Source, NOT NULL.
- ExternalRecordId, SourceUrl: TEXT, NULL.
- DisplayName, PropertyType, AddressText, Region, City, District: TEXT, NULL.
- LatitudeE6, LongitudeE6: INTEGER, NULL.
- ApproxAreaHundredthsSqm: INTEGER, NULL.
- DiscoveryStatus: TEXT, NOT NULL — New / NeedsReview / Verified / Promoted / Rejected.
- ConfidenceScore: INTEGER, NULL — шкала 0–1000, не вероятность.
- RawPayloadJson, ContentHash: TEXT, NULL.
- FirstSeenUtc, LastSeenUtc, CreatedUtc, UpdatedUtc: TEXT, NOT NULL.
- PromotedPropertyId: INTEGER FK Property, NULL — заполняется после проверки/создания Property.

Индексы: (SourceId, ExternalRecordId), (DiscoveryStatus, LastSeenUtc), адресные поля и координаты по сценариям поиска. Уникальность ExternalRecordId — частичная по SourceId при NOT NULL. Нельзя автоматически превращать неподтверждённый PropertyLead в подтверждённый Property только по совпадению адреса.

### OwnerLead — потенциальный собственник или организация для контакта

Рабочая карточка поиска и проверки стороны, которая может владеть объектом или представлять его.

- Id: INTEGER PK.
- ContactId: INTEGER FK Contact, NOT NULL — физическое лицо или организация; для организации использовать ContactType=Company.
- PropertyId: INTEGER FK Property, NULL.
- PropertyLeadId: INTEGER FK PropertyLead, NULL.
- LeadStatus: TEXT, NOT NULL — New / Researching / ContactFound / VerificationRequired / Verified / Contacted / NotRelevant / Rejected.
- ClaimedRole: TEXT, NOT NULL — Owner / OwnerRepresentative / ManagementCompany / LeasingDepartment / Tenant / Broker / Unknown.
- VerificationStatus: TEXT, NOT NULL — Unverified / PartiallyVerified / Verified / Disputed.
- ConfidenceScore: INTEGER, NULL — шкала 0–1000, не вероятность.
- Notes: TEXT, NULL.
- CreatedUtc, UpdatedUtc: TEXT, NOT NULL.

CHECK: PropertyId и PropertyLeadId не должны быть одновременно заполнены. Контакт может быть связан с несколькими объектами и иметь разные роли. Статус Verified допускается только после явного подтверждения пользователем или надёжным допустимым источником; AI-оценка сама по себе подтверждением не является. Индексы по LeadStatus, ContactId, PropertyId, PropertyLeadId.

### PropertyContact — связь контакта с подтверждённым объектом

- Id: INTEGER PK.
- PropertyId: INTEGER FK Property, NOT NULL.
- ContactId: INTEGER FK Contact, NOT NULL.
- Role: TEXT, NOT NULL — Owner / OwnerRepresentative / ManagementCompany / LeasingDepartment / Tenant / Broker / Unknown.
- VerificationStatus: TEXT, NOT NULL — Unverified / PartiallyVerified / Verified / Disputed.
- ConfidenceScore: INTEGER, NULL — шкала 0–1000, не вероятность.
- IsPrimary: INTEGER bool, NOT NULL.
- Notes: TEXT, NULL.
- CreatedUtc, UpdatedUtc: TEXT, NOT NULL.

Не вводить уникальность ContactId+PropertyId без Role: одна компания может иметь несколько функций. Индексы PropertyId, ContactId, VerificationStatus. Связь не доказывает право собственности, пока VerificationStatus не Verified и не указано основание.

### ContactEvidence — источник подтверждения связи контакта с объектом

- Id: INTEGER PK.
- PropertyContactId: INTEGER FK PropertyContact, NULL.
- OwnerLeadId: INTEGER FK OwnerLead, NULL.
- SourceId: INTEGER FK Source, NULL — если подтверждение пришло из зарегистрированного источника.
- EvidenceType: TEXT, NOT NULL — OfficialWebsite / PublicRegistry / CompanyDisclosure / BusinessDirectory / DirectConfirmation / UserNote / Other.
- EvidenceUrl: TEXT, NULL.
- EvidenceTitle: TEXT, NULL.
- EvidenceExcerpt: TEXT, NULL — короткий фрагмент, необходимый для объяснения связи.
- CapturedUtc: TEXT, NOT NULL.
- CheckedUtc: TEXT, NULL.
- VerificationStatus: TEXT, NOT NULL — Unchecked / Supports / Contradicts / Outdated.
- Notes: TEXT, NULL.

CHECK: ровно одно из PropertyContactId или OwnerLeadId заполнено. EvidenceUrl и SourceId могут отсутствовать для пользовательской заметки или прямого подтверждения. Сохранять URL, дату проверки и контекст, чтобы пользователь мог перепроверить происхождение сведений. Не сохранять избыточные персональные данные и закрытые сведения.


## 3. Связи

- Source 1:N Listing и PropertyLead.
- Source 1:N CollectionRun.
- Property 1:N Listing; FK на стороне Listing nullable.
- Listing 1:N ListingSnapshot.
- Listing 1:N AIAnalysis.
- Contact N:N Listing через ContactListing.
- Contact 1:N DealRequest.
- DealRequest 1:N DealRequestLocation.
- DealRequest 1:N ContactListing (необязательно).
- CollectionRun 1:N ListingSnapshot (FK nullable).
- PropertyMatchCandidate связывает две записи Listing в ролях A и B.
- Source 1:N PropertyLead; PropertyLead может быть преобразован в Property после проверки.
- Contact 1:N OwnerLead; OwnerLead относится к Property либо PropertyLead.
- Property N:N Contact через PropertyContact.
- PropertyContact и OwnerLead имеют отдельные записи ContactEvidence.

## 4. Соглашения SQLite / EF Core

- Внутренние ключи: INTEGER PK; при реализации использовать единый тип long для ID.
- UTC: DateTimeOffset на границах приложения; сохранять нормализованное UTC значение единообразно в ISO-8601.
- Bool: INTEGER 0/1.
- JSON: TEXT; для изменяемых форматов указывать версию схемы.
- Enum: TEXT с явными конвертерами и тестами стабильности кодов.
- Money: INTEGER minor units + currency code; никаких double.
- Area: INTEGER hundredths of square metre; никаких float/double для расчётов.
- Координаты: INTEGER microdegrees с проверкой допустимого диапазона.
- Удаление: Restrict по умолчанию; архивирование вместо удаления.
- Все изменения схемы — EF Core migrations. Включить foreign_keys и проверять их в интеграционных тестах.
- MVP — один локальный пользовательский экземпляр, без синхронной записи с нескольких компьютеров.
- Индексы добавлять под реальные сценарии фильтрации, а не для каждого столбца.

## 5. Контракты Application

### Source Adapters

Для источников объявлений сохраняется ISourceAdapter. Для поиска объектов и владельцев добавляются отдельные контракты IPropertyDiscoveryAdapter и IOwnerDiscoveryAdapter. Один внешний сайт может реализовывать один или несколько контрактов; Source.AdapterKind отражает набор возможностей.

Схематичный контракт объявления:

- ISourceAdapter: Key, DisplayName и FetchAsync(SourceFetchRequest, CancellationToken) → SourceFetchBatch.
- SourceFetchRequest: SourceId, ConfigurationJson (только несекретный), ContinuationCursor, ChangedSinceUtc, PageSize.
- SourceFetchBatch: Records, NextCursor, HasMore, Warnings.
- RawListingRecord: ExternalId, SourceUrl, RawJson, ObservedAtUtc, PublishedAtUtc, SourceUpdatedAtUtc.

Адаптер только получает данные и возвращает исходные записи. Он не пишет в SQLite и не обращается к WPF. Orchestrator отвечает за CollectionRun, валидацию, нормализацию, дедупликацию, сохранение и snapshots. Все операции поддерживают CancellationToken. Курсор — непрозрачное значение конкретного адаптера. Ошибка одного адаптера не останавливает остальные. Секреты передаются отдельно через будущий защищённый сервис.

### AI Provider

- IAiAnalysisProvider: ProviderKey и AnalyzeAsync(AiAnalysisRequest, CancellationToken) → AiAnalysisResult.
- AiAnalysisRequest: InputJson, OutputSchemaVersion, PromptVersion.
- AiAnalysisResult: ModelKey, Summary, ResultJson, TokensInput, TokensOutput, CostMinor, CostCurrencyCode.

Application service создаёт AIAnalysis и управляет статусами. Провайдер вызывает модель и возвращает результат, но не сохраняет его в БД. Поставщик и модель остаются открытым решением. В запрос отправляется минимум необходимых данных; контакты и персональные данные исключаются, если они не нужны.

## 6. Планировщик сбора

Пять минут — целевой интервал мониторинга при запущенном приложении, а не гарантия опроса каждого сайта ровно каждые 300 секунд. У каждого Source свой PollIntervalSeconds, throttling и cursor. Запуски одного источника не пересекаются; при медленном предыдущем запуске новый пропускается или переносится. Retry ограничены, с exponential backoff и jitter. Соблюдаются официальные API, условия использования и лимиты источника. Если источник не допускает такой интервал, его фактический интервал будет больше. Запрещён обход CAPTCHA, авторизации и paywall.

### Поиск объектов и потенциальных собственников

IPropertyDiscoveryAdapter получает доступные сведения об объектах из сайтов бизнес-центров, владельцев недвижимости, каталогов и других разрешённых источников и возвращает PropertyDiscoveryRecord: внешний ID, URL, название, адрес, тип, примерную площадь, координаты, raw JSON и дату наблюдения.

IOwnerDiscoveryAdapter возвращает OwnerDiscoveryRecord: наименование/имя контакта, опубликованные каналы связи, заявленную роль (собственник, управляющая компания, отдел аренды, представитель и т.п.), URL источника и дату получения. Результат всегда предварительный: адаптер не вправе помечать контакт подтверждённым собственником только на основании совпадения названия или адреса.

Application создаёт PropertyLead и OwnerLead, сохраняет ContactEvidence и организует проверку. После проверки PropertyLead может быть преобразован в Property; связь контакта с объектом хранится в PropertyContact. В UI обязательно показывать роль, статус подтверждения, дату проверки и источник каждого сведения.

Прямой поиск ориентирован в первую очередь на опубликованные корпоративные контакты и законно доступные сведения. Доступ к персональным данным правообладателей может быть ограничен законом или правилами реестра; приложение не должно обходить ограничения доступа, собирать закрытые персональные данные или выдавать косвенные признаки за подтверждение права собственности.

### AI и проверка

AI может ранжировать кандидатов, извлекать характеристики из открытых страниц, сопоставлять адреса и объяснять основания связи. AI не является источником юридического подтверждения собственности. Итоговый статус Verified требует явного проверяемого основания и решения пользователя/надёжного источника.

## 7. Вне MVP

- Полноценная CRM-воронка, задачи, звонки и календарь.
- Полноценная юридическая проверка прав собственности и интеграция с закрытыми реестрами.
- GIS-полигоны и сложные геозоны.
- Хранение изображений и файлов внутри SQLite.
- Автоматическое слияние Property и сложный вероятностный matching.
- Синхронизация между устройствами/облачная БД.
- Секреты источников в таблицах Source.

Эти функции можно добавить миграциями после проверки MVP.
