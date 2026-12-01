# SaaS E-Commerce Multi-Tenant Platform

## 1. Опис предметної області та Bounded Contexts
Система є мультитенантною e-commerce платформою (SaaS), яка дозволяє незалежним мерчантам створювати власні вітрини, керувати каталогом товарів, обробляти замовлення та взаємодіяти з клієнтами через систему відгуків і Q&A.

Архітектура розділена на 3 незалежні обмежені контексти за патерном **Database-per-Service**:

## Діаграма для зображення 3 БД та їх звязків між собою (повні діаграми SQL БД в docs)
![ERD Diagram](docs/MicroserviceDatabasesERD.png)

1. **Ordering Context (`ordering_db` — PostgreSQL):**
   * *Відповідальність:* Транзакційне оформлення покупок, логістика, відстеження статусів (State Machine) та резервування залишків.
   * *Сутності:* `customers`, `orders`, `order_details`, `products_local`, `order_items`, `order_status_history`.

2. **Merchant Workspace & Catalog Context (`catalog_db` — PostgreSQL):**
   * *Відповідальність:* Адміністрування магазинів, персонал, ієрархічні каталоги та картки товарів (з характеристиками та медіа).
   * *Сутності:* `users`, `stores`, `categories`, `products`, `product_details`, `product_images`, `store_employees`.

3. **Showcase & Reviews Context (`showcase_db` — MongoDB):**
   * *Відповідальність:* Високонавантажене читання публічних вітрин, поліморфні відгуки з фото, гілки Q&A.
   * *Колекції:* `storefront_showcases`, `reviews`, `product_discussions`, `discussion_messages`.

---

## 2. Фізична автономність баз даних
Між трьома базами даних **повністю відсутні фізичні FOREIGN KEY**. Бази автономні й можуть масштабуватися незалежно. Інтеграція відбувається на рівні додатку через спільні UUID:
* `catalog_db.stores.id` ↔ `ordering_db.orders.store_id` ↔ `showcase_db.storefront_showcases.storeId`
* `catalog_db.products.id` ↔ `ordering_db.products_local.id` ↔ `showcase_db.reviews.productId`

**Запит для перевірки відсутності зовнішніх FK (PostgreSQL):**
```sql
SELECT tc.table_schema, tc.table_name, kcu.column_name, ccu.table_name AS referenced_table
FROM information_schema.table_constraints tc
JOIN information_schema.key_column_usage kcu ON tc.constraint_name = kcu.constraint_name
JOIN information_schema.constraint_column_usage ccu ON ccu.constraint_name = tc.constraint_name
WHERE tc.constraint_type = 'FOREIGN KEY'; 
```

## 3. Політика дублювання даних (Data Duplication Policy)

Правило: у кожного дубльованого поля є єдиний власник (Master). Копії є або **знімком** (не оновлюється), або **копією для читання** (оновлюється подіями власника, eventual consistency; механізм доставки подій реалізується в Лаб. 08). Незалежне редагування однієї копії у двох сервісах (dual write) заборонене.

### 3.1. Catalog DB → Ordering DB

| Поле | Де зберігається (Replica) | Джерело (Master) | Політика узгодженості |
| :--- | :--- | :--- | :--- |
| `name`, `price`, `is_active` | `ordering_db.products_local` | `catalog_db.products` | **Eventual Consistency:** оновлюється асинхронно через події (`ProductPriceChangedEvent`, `ProductRenamedEvent`) процедурою `usp_sync_product`. Застарілі події ігноруються за `source_updated_at`. Дозволяє валідувати кошик без HTTP-запитів до каталогу. |
| `product_name`, `unit_price` | `ordering_db.order_items` | `catalog_db.products` (через `products_local`) | **Snapshot (історичний знімок):** фіксується транзакційно в момент покупки, ніколи не оновлюється. Захищає фінансові дані чека від змін у каталозі. |
| `store_id` | `ordering_db.customers`, `orders`, `order_items`, `products_local` | `catalog_db.stores.id` | **Логічне посилання за ID без FK:** значення незмінне, використовується як ідентифікатор тенанта. Існування магазину перевіряє прикладний код. |

### 3.2. Catalog DB → Showcase DB (MongoDB)

| Поле | Де зберігається (Replica) | Джерело (Master) | Політика узгодженості |
| :--- | :--- | :--- | :--- |
| `productName` | `showcase_db.reviews`, `product_discussions` | `catalog_db.products.name` | **Eventual Consistency:** оновлюється подією `ProductRenamedEvent` (`updateMany` за `productId`). Денормалізація для швидкого рендерингу карток відгуків одним запитом. |
| `storeName`, `slug` | `showcase_db.storefront_showcases` | `catalog_db.stores.name`, `slug` | **Eventual Consistency:** оновлюється подією `StoreRenamed`. Відображення шапки магазину на вітрині без JOIN-ів. |
| `storeId`, `productId` | усі колекції `showcase_db` | `catalog_db.stores.id`, `products.id` | **Логічне посилання за ID без FK:** значення незмінні. |
| `sender.id`, `sender.name` (тип `Merchant`) | `showcase_db.discussion_messages` | `catalog_db.users` | **Snapshot:** фіксується на момент повідомлення, не оновлюється. |

### 3.3. Ordering DB → Showcase DB (MongoDB)

| Поле | Де зберігається (Replica) | Джерело (Master) | Політика узгодженості |
| :--- | :--- | :--- | :--- |
| `author.customerId`, `orderId` | `showcase_db.reviews` | `ordering_db.customers.id`, `orders.id` | **Логічне посилання за ID без FK:** значення незмінні, існування замовлення перевіряє прикладний код при створенні відгуку. |
| `author.name` | `showcase_db.reviews` | `ordering_db.customers.full_name` | **Snapshot:** фіксується на момент відгуку, не оновлюється. |
| `author.verifiedBuyer` | `showcase_db.reviews` | `ordering_db.orders.status` | **Snapshot (обчислюється один раз):** `true`, якщо на момент створення відгуку замовлення має статус `Paid` або `Shipped`. Надалі не змінюється. |
| `sender.id`, `sender.name` (тип `Customer`) | `showcase_db.discussion_messages` | `ordering_db.customers` | **Snapshot:** фіксується на момент повідомлення, не оновлюється. |



## Інструкція з розгортання баз даних

Усі скрипти є ідемпотентними, тому повторний запуск не створює дублікатів і не призводить до помилок.

Розгортання всіх трьох баз даних виконується послідовно: створення баз даних, застосування DDL-схем, реєстрація процедур, наповнення початковими даними (seed) та ініціалізація MongoDB-колекцій з валідацією схем.

```bash
# 1. Ordering DB (PostgreSQL)
psql -U postgres -c "CREATE DATABASE ordering_db;"
psql -U postgres -d ordering_db -f db/p1/schema.sql
psql -U postgres -d ordering_db -f db/p1/procedures.sql
psql -U postgres -d ordering_db -f db/p1/seed.sql

# 2. Catalog DB (PostgreSQL)
psql -U postgres -c "CREATE DATABASE catalog_db;"
psql -U postgres -d catalog_db -f db/p2/schema.sql
psql -U postgres -d catalog_db -f db/p2/seed.sql

# 3. Showcase DB (MongoDB)
mongosh "mongodb://localhost:27017/showcase_db" db/p3/collections.js
mongosh "mongodb://localhost:27017/showcase_db" db/p3/seed.js
```

### Приклад тесту перевірки неприпустимого переходу (State Machine):
Спроба відвантажити неоплачене замовлення викличе керовану помилку ORD04:
```sql
psql -U postgres -d ordering_db -c "CALL
usp_change_order_status('019273c8-0004-7000-8000-000000000004',
'11111111-1111-1111-1111-111111111111', 1, 'Shipped', 'test_user',
'test');"
```

```diff
- ERROR:  Cannot ship unpaid prepaid order 019273c8-0004-7000-8000-000000000004
- CONTEXT:  PL/pgSQL function usp_change_order_status(uuid,uuid,integer,character varying,character varying,character varying) line 33 at RAISE
```


---

## 4. Тришарова архітектура на базі ADO.NET та Dapper (.NET 10 & .NET Aspire)

### 4.1. Архітектура та схема рішення (Project Structure)
Мікросервіс **`Orders`** реалізовано як автономну вертикаль (Vertical Slice) з односпрямованим потоком залежностей `Api ➔ Bll ➔ Dal ➔ Domain`:
* **`Services/Orders/Orders.Domain`**: сутності предметної області (`Customer`, `Order`, `OrderItem`, `OrderDetails`, `ProductLocal`, `OrderStatusHistory`) та доменні винятки (`NotFoundException`, `BusinessConflictException`, `ValidationException`).
* **`Services/Orders/Orders.Dal`**: шар доступу до даних. Інкапсулює всі SQL-запити:
  * Чистий ADO.NET (`CustomerRepository` на базі `NpgsqlConnection`/`NpgsqlCommand`);
  * Dapper репозиторії з multi-mapping та викликами збережених процедур (`OrderRepository`, `ProductRepository`);
  * `UnitOfWork` для координації транзакцій (`BeginTransactionAsync`, `CommitAsync`, `RollbackAsync`);
  * Централізований мапінг винятків PostgreSQL (`PostgresExceptionMapper`).
* **`Services/Orders/Orders.Bll`**: шар бізнес-логіки. Включає DTO для API, централізовані профілі AutoMapper (`OrderMappingProfile`), дворівневу валідацію (DataAnnotations + стан БД) та сервіси (`OrderService`, `CustomerService`).
* **`Services/Orders/Orders.Api`**: тонкі асинхронні Web API контролери (`OrdersController`, `CustomersController`) з атрибутною маршрутизацією, `CancellationToken` та глобальним обробником помилок `DomainExceptionHandler` (RFC 7807 ProblemDetails).
* **`Platform.AppHost`**: проєкт оркестрації .NET Aspire, який зв'язує API з базою даних `OrdersDb`.

---

### 4.2. Інструкція із запуску (How to Run)

#### Варіант 1: Запуск через .NET Aspire (Рекомендовано)
Запуск оркестратора однією командою з кореня репозиторію:
```bash
dotnet run --project Platform.AppHost
```
Після старту відкривається **Aspire Dashboard** (за адресою `https://localhost:17...`), де доступні метрики, трейси, логи та посилання на Swagger UI сервісу `orders-api`.

#### Варіант 2: Автономний запуск Orders.Api
```bash
dotnet run --project Services/Orders/Orders.Api
```
Інтерактивна документація Swagger доступна за адресою:
👉 `http://localhost:5096/swagger` (або `https://localhost:7071/swagger`).

---

### 4.3. Приклади HTTP-запитів до API (curl / Postman)

#### 1. Створення клієнта (чистий ADO.NET + процедура `usp_create_customer`)
```bash
curl -X POST "http://localhost:5096/api/customers" \
  -H "Content-Type: application/json" \
  -d '{
    "storeId": "11111111-1111-1111-1111-111111111111",
    "phone": "+380501112233",
    "email": "ivan.petrenko@example.com",
    "fullName": "Іван Петренко",
    "password": "SecurePassword123!"
  }'
```
*Очікувана відповідь:* `201 Created` із заголовком `Location` та даними створеного клієнта.

#### 2. Оформлення замовлення (Dapper + процедура `usp_create_order` з резервуванням залишків)
```bash
curl -X POST "http://localhost:5096/api/orders" \
  -H "Content-Type: application/json" \
  -d '{
    "storeId": "11111111-1111-1111-1111-111111111111",
    "customerPhone": "+380501112233",
    "customerFullName": "Іван Петренко",
    "customerEmail": "ivan.petrenko@example.com",
    "deliveryProvider": "NovaPoshta",
    "city": "Київ",
    "warehouseAddress": "Відділення №15, вул. Хрещатик, 22",
    "recipientPhone": "+380501112233",
    "paymentMethod": "Prepaid",
    "items": [
      {
        "productId": "019273c8-0001-7000-8000-000000000001",
        "quantity": 2
      }
    ]
  }'
```
*Очікувана відповідь:* `201 Created` з повним агрегатом замовлення `OrderDto`.

#### 3. Підтвердження оплати (Транзакційна операція через UnitOfWork: Orders + Products)
```bash
curl -X POST "http://localhost:5096/api/orders/019273c8-0004-7000-8000-000000000004/pay?storeId=11111111-1111-1111-1111-111111111111"
```
*Очікувана відповідь:* `200 OK` (переводить замовлення `Prepaid` зі статусу `Submitted` в `Paid`).

#### 4. Обробка бізнес-конфлікту (RFC 7807 ProblemDetails 409 Conflict)
Спроба зміни статусу з конфліктом оптимістичного блокування версії (`expectedVersion = 999`):
```bash
curl -X PUT "http://localhost:5096/api/orders/019273c8-0004-7000-8000-000000000004/status" \
  -H "Content-Type: application/json" \
  -d '{
    "storeId": "11111111-1111-1111-1111-111111111111",
    "expectedVersion": 999,
    "newStatus": "Shipped",
    "changedBy": "operator"
  }'
```
*Очікувана відповідь:* `409 Conflict` у форматі ProblemDetails:
```json
{
  "type": "about:blank",
  "title": "Business Conflict",
  "status": 409,
  "detail": "Concurrency conflict for order 019273c8-0004-7000-8000-000000000004. Current version: 1, expected: 999",
  "instance": "PUT /api/orders/019273c8-0004-7000-8000-000000000004/status"
}
```


---

## 5. Лабораторна 03: Catalog Service (3-Layer Architecture, EF Core, Multi-Tenancy)

### 5.1. Структура проєкту
* **`Catalog.Domain`**: Сутності `Product`, `Category`, `Store`, `User`, `StoreEmployee`, перерахування `ProductStatus`, `EmployeeRole`. Чистий домен без зовнішніх залежностей.
* **`Catalog.Dal`**: `CatalogDbContext`, конфігурації сутностей (`IEntityTypeConfiguration<T>`), глобальні Query Filters для мультитенантності (`TenantId` / `StoreId`), міграції EF Core, `CatalogDataSeeder`.
* **`Catalog.Bll`**: Сервіси бізнес-логіки (`IProductService`, `ProductService`), DTO, мапінг.
* **`Catalog.Api`**: REST API контролери (`ProductsController`, `StoresController`), Swagger/OpenAPI, Middleware обробки винятків (`GlobalExceptionHandler`).

### 5.2. Інструкція запуску Catalog Service
```bash
dotnet run --project Services/Catalog/Catalog.Api/Catalog.Api.csproj
```
* **Swagger UI:** `http://localhost:5167/swagger`

---

## 6. Лабораторна 04: Reviews Service (Clean Architecture, CQRS, MediatR, MongoDB)

### 6.1. Архітектурні шари та напрямок залежностей
```
[ Reviews.WebApi (Presentation) ]
       │                   │
       ▼                   ▼
[ Reviews.Application ] ◄── [ Reviews.Infrastructure ]
       │
       ▼
[ Reviews.Domain (Enterprise Business Rules) ]
```
1. **`Reviews.Domain`** — ядро системи. Сутності (`Review`, `StorefrontShowcase`, `ProductDiscussion`), Value Objects (`Author`, `Rating`, `DeliveryRating`, `Branding`), події та інтерфейси репозиторіїв (`IReviewRepository`, `IStorefrontRepository`). Жодних зовнішніх залежностей (окрім BSON-ідентифікаторів).
2. **`Reviews.Application`** — сценарії використання (Use Cases) за патерном **CQRS**:
   * **Commands:** `CreateReview`, `UpdateReview`, `DeleteReview`, `UpdateStorefrontBranding`.
   * **Queries:** `GetReviewById`, `GetReviewsList`, `GetStorefrontBySlug`.
   * **MediatR Pipeline Behaviors:**
     * `LoggingBehavior<TRequest, TResponse>`: логування вхідного/вихідного запиту.
     * `ValidationBehavior<TRequest, TResponse>`: валідація через FluentValidation перед виконанням хендлера.
     * `PerformanceBehavior<TRequest, TResponse>`: виявлення запитів, що тривають > 500 мс.
3. **`Reviews.Infrastructure`** — збереження даних та зовнішні інтеграції:
   * `MongoDbContext`: доступ до колекцій `reviews` та `storefront_showcases`.
   * `BsonClassMap` конфігурація: інкапсуляція приватних полів (`_comments`), мапінг Value Objects через `MapCreator`.
   * `ReviewRepository`: реалізація оптимістичного блокування (`Version` increment + `ReplaceOneAsync(r => r.Id == id && r.Version == expectedVersion)`).
   * `IndexCreationService`: складений індекс (`ProductId` + `Rating`), текстовий індекс (`Text` + `ProductName`), унікальний індекс (`StorefrontShowcases.Slug`).
   * `ReviewSeeder`: ідемпотентний сідінг даних із перевіркою існування документів.
4. **`Reviews.WebApi`** — API контролери (`ReviewsController`, `StorefrontsController`) через тонку шину `ISender`, обробка глобальних винятків через `IExceptionHandler` (`GlobalExceptionHandler`), підтримка RFC 7807 ProblemDetails (400, 404, 409, 503).

### 6.2. Оркестрація .NET Aspire
Запуск через Aspire AppHost автоматично піднімає MongoDB контейнер та конфігурує підключення:
```bash
dotnet run --project Platform.AppHost/Platform.AppHost.csproj
```
Або запуск окремого Reviews.WebApi (вимагає локальний MongoDB на localhost:27017 або за рядком підключення в appsettings.json):
```bash
dotnet run --project Services/Reviews/Reviews.WebApi/Reviews.WebApi.csproj
```
* **Swagger UI:** `http://localhost:5282/swagger`

### 6.3. Приклади curl-запитів до Reviews API

#### 1. Отримати список відгуків з пагінацією
```bash
curl -X GET "http://localhost:5282/api/reviews?page=1&pageSize=10" \
  -H "Accept: application/json"
```

#### 2. Створити новий відгук (POST з перевіркою через FluentValidation)
```bash
curl -X POST "http://localhost:5282/api/reviews" \
  -H "Content-Type: application/json" \
  -d '{
    "productId": 42,
    "productName": "Ноутбук X15 Pro",
    "authorId": "u-101",
    "authorName": "Олександр",
    "rating": 5,
    "text": "Відмінний пристрій, дуже швидкий та тихий у роботі!"
  }'
```
*Очікувана відповідь:* `201 Created` з заголовком `Location: /api/reviews/{id}` та ETag `W/"1"`.

#### 3. Отримати вітрину магазину за slug (GET)
```bash
curl -X GET "http://localhost:5282/api/storefronts/magia-parfumiv" \
  -H "Accept: application/json"
```

#### 4. Оновити брендинг вітрини (PUT)
```bash
curl -X PUT "http://localhost:5282/api/storefronts/11111111-1111-1111-1111-111111111111/branding" \
  -H "Content-Type: application/json" \
  -d '{
    "color": "#990033",
    "fontFamily": "Playfair Display, serif",
    "logoUrl": "https://cdn.example.com/stores/logo.png"
  }'
```
*Очікувана відповідь:* `204 No Content`.


---

## 7. Мікросервісна платформа на .NET Aspire (Лабораторна робота 5)

### 7.1. Архітектура платформи
Платформа побудована на базі оркестрації **.NET Aspire** і об'єднує 3 мікросервіси предметної області (`Orders.Api`, `Catalog.Api`, `Reviews.WebApi`) та 3 нові проєкти інфраструктурної платформи:

1. **`Platform.ServiceDefaults`** — спільна конфігурація:
   * **OpenTelemetry:** збір розподілених трейсів (HTTP, ASP.NET Core, PostgreSQL Npgsql, EF Core, MongoDB DiagnosticSource) та метрик.
   * **Serilog:** структуроване логування у компактному JSON-форматі (`CompactJsonFormatter`) з полями `Timestamp`, `Level`, `Message`, `CorrelationId`, `SourceContext`.
   * **CorrelationId:** `CorrelationIdMiddleware` для генерації/читання `X-Correlation-Id` та `CorrelationIdHandler` (`DelegatingHandler`) для прокидання заголовка між сервісами.
   * **HealthChecks:** кінцеві точки перевірки стану `/health` та `/alive`.
   * **Service Discovery & Resilience:** автоматичне визначення адрес сервісів за іменами та політики стійкості (Polly retry/timeout).

2. **`Platform.ApiGateway`** — єдина точка входу на порту `5000`:
   * Зворотний проксі на базі **YARP (Yet Another Reverse Proxy)**.
   * Маршрутизація до мікросервісів через Aspire Service Discovery (`http://orders-api`, `http://catalog-api`, `http://reviews-api`, `http://aggregator`).
   * Логування рішень маршрутизації (`RouteId`, `ClusterId`, `Destination`) у власному middleware.

3. **`Platform.Aggregator`** — Gateway Aggregation Pattern:
   * Типізовані клієнти з DI: `OrdersClient`, `CatalogClient`, `ReviewsClient`.
   * Паралельні запити через **`Task.WhenAll`** для мінімізації часу очікування.
   * **Graceful Degradation (стійкість до часткових збоїв):** при збої або недоступності сателітного сервісу агрегатор повертає доступні дані замовлення та додає деталі збою у масив `warnings`, уникаючи помилки 500.
   * Композитний DTO `FullOrderDto` з `camelCase` серіалізацією та ігноруванням `null` полів (`JsonIgnoreCondition.WhenWritingNull`).

4. **`Platform.AppHost`** — оркестратор .NET Aspire:
   * Автоматичне підняття контейнерів PostgreSQL та MongoDB із персистентними томами (`.WithDataVolume()`).
   * Ланцюжки очікування готовності (`WaitFor`) для запобігання запуску API до підняття баз даних та залежних сервісів.

---

### 7.2. Таблиця маршрутів YARP API Gateway (порт 5000)

| Маршрут (Path) | Кластер призначення | Service Discovery URL | Балансування |
| :--- | :--- | :--- | :--- |
| `/api/aggregator/{**catch-all}` (Order 1) | `aggregator` | `http://aggregator` | - |
| `/api/orders/{**catch-all}` | `orders` | `http://orders-api` | - |
| `/api/products/{**catch-all}` | `catalog` | `http://catalog-api` | `RoundRobin` |
| `/api/categories/{**catch-all}` | `catalog` | `http://catalog-api` | `RoundRobin` |
| `/api/stores/{**catch-all}` | `catalog` | `http://catalog-api` | `RoundRobin` |
| `/api/reviews/{**catch-all}` | `reviews` | `http://reviews-api` | - |
| `/api/storefronts/{**catch-all}` | `reviews` | `http://reviews-api` | - |

---

### 7.3. Приклади curl-запитів через API Gateway (порт 5000)

#### 1. Агреговане повне замовлення (Gateway Aggregator Pattern)
```bash
curl -X GET "http://localhost:5000/api/aggregator/orders/019273c8-0001-7000-8000-000000000001/full?storeId=11111111-1111-1111-1111-111111111111" \
  -H "X-Correlation-Id: test-corr-001" \
  -H "Accept: application/json"
```

#### 2. Список товарів каталогу через Gateway
```bash
curl -X GET "http://localhost:5000/api/products?storeId=11111111-1111-1111-1111-111111111111" \
  -H "Accept: application/json"
```

#### 3. Перегляд замовлення через Gateway
```bash
curl -X GET "http://localhost:5000/api/orders/019273c8-0001-7000-8000-000000000001?storeId=11111111-1111-1111-1111-111111111111" \
  -H "Accept: application/json"
```

#### 4. Список відгуків через Gateway
```bash
curl -X GET "http://localhost:5000/api/reviews?page=1&pageSize=10" \
  -H "Accept: application/json"
```

---

### 7.4. Запуск платформи

Запуск усього середовища здійснюється однією командою з кореня репозиторію:
```bash
dotnet run --project Platform.AppHost/Platform.AppHost.csproj
```
Після запуску відкриється .NET Aspire Dashboard (посилання в консолі, наприклад `http://localhost:17244`), де доступні:
* **Resources:** моніторинг стану всіх сервісів та баз даних.
* **Structured logs:** перегляд структурованих JSON логів з фільтрацією за `CorrelationId`.
* **Traces:** наскрізні розподілені трейси запитів від Gateway до мікросервісів та звернень до PostgreSQL і MongoDB.

---

## 8. Стійкість (Resilience), Бізнес-метрики та Health Checks

### 8.1. Обґрунтування політик стійкості (Resilience Policies) для клієнтів Aggregator

| Клієнт | Критичність | Протокол | Політика Retry | Circuit Breaker | Таймаути (Спроба / Загальний) | Обґрунтування вибору |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| **Catalog** | **Критичний** | gRPC / HTTP | 4 спроби (gRPC `ServiceConfig`) / 5 спроб (HTTP), Exponential Jitter | Чутливий (`FailureRatio: 0.3`, поріг 10, пауза 15с) | 3с / 30с | Без даних товару агрегатор не може сформувати чек або показати замовлення. Потрібно наполегливо боротися за відновлення зв'язку, але при частих збоях (30%) розмикати коло для захисту сервісу від перевантаження. |
| **Orders** | **Критичний** | gRPC / HTTP | 4 спроби (gRPC `ServiceConfig`) / 5 спроб (HTTP), Exponential Jitter | Чутливий (`FailureRatio: 0.3`, поріг 10, пауза 15с) | 3с / 30с | Замовлення є ядром фінансових транзакцій. Retry вимкнено для небезпечних методів (`DisableForUnsafeHttpMethods()`), щоб уникнути дублювання платежів. |
| **Reviews** | **Некритичний** | gRPC / HTTP | 2 спроби (gRPC) / 1 спроба (HTTP), Exponential Jitter | Толерантний (`FailureRatio: 0.7`, поріг 10, пауза 5с) | 2с / 5с | Відгуки є допоміжною інформацією. Якщо сервіс відгуків недоступний або повільний, агрегатор швидко здається (Fail Fast) і повертає замовлення без відгуків з попередженням (`Graceful Degradation`). |

### 8.2. Health Checks (Liveness, Readiness, gRPC, DB, Redis)

Впроваджено комплексний багаторівневий моніторинг здоров'я:
1. **Liveness (`/health/live`)**:
   - Швидка перевірка працездатності процесу (< 100 мс) за тегом `live` без звернення до зовнішніх залежностей.
2. **Readiness (`/health/ready`)**:
   - Повна діагностика готовності приймати трафік за тегом `ready` з JSON-деталізацією кожного компонента:
     - `orders-db`, `catalog-db` (PostgreSQL `SELECT 1`, таймаут 5с);
     - `reviews-db` (MongoDB ping, таймаут 5с);
     - `redis-cache` (Redis ping, таймаут 3с, статус **`HealthStatus.Degraded`** — недоступність кешу не блокує систему);
     - `catalog-api`, `orders-api` (gRPC Health Checking Protocol через `Health.HealthClient`).
3. **Aspire Dashboard Integration**:
   - Усі сервіси підключені через `.WithHttpHealthCheck("/health")` у `Platform.AppHost/AppHost.cs`, що відображає кольоровий статус у панелі ресурсів Aspire.

### 8.3. Бізнес-метрики (OpenTelemetry Meter API)

Впроваджено спеціалізовані метрики за допомогою `IMeterFactory`:
- **Лічильники (`Counter<long>`)**:
  - `orders.created`, `orders.confirmed` (тег `order.status`);
  - `products.updated` (тег `operation`).
- **Гістограми затримок (`Histogram<double>`)**:
  - `orders.operation.duration`, `products.operation.duration` (у мілісекундах `ms`).
  - Фіксація тривалості для успішних (`status: "success"`) та невдалих (`status: "failure"`) операцій за допомогою `Stopwatch`.
- **ObservableGauge**:
  - `orders.awaiting_validation` (кількість замовлень, що очікують підтвердження);
  - `products.active_count` (кількість активних товарів).
- **Метрики Polly**:
  - Метрика `Polly` зареєстрована в `ServiceDefaults` для візуалізації подій retry та circuit breaker у веб-панелі Aspire.

---

## 9. Подієва мікросервісна архітектура з RabbitMQ

### 9.1. Топологія брокера повідомлень

Декларативне створення топології відбувається під час старту споживачів (`RabbitMqTopology.DeclareTopologyAsync`) з використанням клієнтської бібліотеки **RabbitMQ.Client 7.x** (повністю асинхронний API на базі `IChannel`):

```mermaid
flowchart LR
    CatalogApi["Catalog.Api (Publisher)"] -->|product.price_changed<br/>product.renamed| Exchange["Topic Exchange:<br/>catalog-events"]
    
    Exchange -->|product.*| OrdersQueue["Queue:<br/>orders.catalog-sync"]
    Exchange -->|product.*| ReviewsQueue["Queue:<br/>reviews.catalog-sync"]
    
    OrdersQueue -->|x-dead-letter-exchange| DLX["Fanout DLX:<br/>catalog-events.dlx"]
    ReviewsQueue -->|x-dead-letter-exchange| DLX
    
    DLX --> OrdersDLQ["DLQ:<br/>orders.catalog-sync.dlq"]
    DLX --> ReviewsDLQ["DLQ:<br/>reviews.catalog-sync.dlq"]
    
    OrdersQueue --> OrdersConsumer["Orders Consumer<br/>(BackgroundService)"]
    ReviewsQueue --> ReviewsConsumer["Reviews Consumer<br/>(BackgroundService)"]
```

| Елемент топології | Тип / Назва | Призначення |
| :--- | :--- | :--- |
| **Topic Exchange** | `catalog-events` (durable) | Головний обмінник для трансляції подій зміни стану сутностей каталогу. |
| **Dead Letter Exchange (DLX)** | `catalog-events.dlx` (fanout, durable) | Обмінник для повідомлень, які не вдалося обробити після вичерпання спроб або через некоректний формат (poison message). |
| **Черга Orders** | `orders.catalog-sync` | Окрема черга сервісу `Orders`, зв'язана за ключем `product.*` з аргументом `x-dead-letter-exchange: catalog-events.dlx`. |
| **Черга Reviews** | `reviews.catalog-sync` | Окрема черга сервісу `Reviews`, зв'язана за ключем `product.*` з аргументом `x-dead-letter-exchange: catalog-events.dlx`. |
| **Черги DLQ** | `orders.catalog-sync.dlq`, `reviews.catalog-sync.dlq` | Черги мертвої літери для аналізу помилкових повідомлень. |

### 9.2. Модель подій та гарантії доставки

1. **Integration Events:**
   - Базовий незмінний record `IntegrationEvent` містить `EventId` (Guid), `OccurredAt` (UTC) та `CorrelationId`.
   - Події публікуються сервісом `Catalog`:
     - `ProductPriceChangedEvent(ProductId, ProductName, OldPrice, NewPrice)` за ключем `product.price_changed`;
     - `ProductRenamedEvent(ProductId, OldName, NewName)` за ключем `product.renamed`.
2. **Публікація лише після збереження (Transactional Boundary):**
   - У `ProductService` виклик `_publisher.PublishAsync(...)` відбувається суворо **після** успішного завершення `SaveChangesAsync`. При збої бази даних подія в брокер не надсилається.
   - Повідомлення надсилаються як стійкі (`Persistent = true`) у форматі `application/json` (camelCase) з унікальним `MessageId` та заголовком `x-correlation-id`.

### 9.3. Реплікація даних та ідемпотентність споживачів

1. **Сервіс Замовлень (`Orders`):**
   - **Ідемпотентність:** таблиця `processed_events` у PostgreSQL. Метод `TryAddAsync` використовує `INSERT ... ON CONFLICT (event_id) DO NOTHING` у спільній транзакції з бізнес-змінами.
   - **Реплікація:** оновлюються лише поля в репліці `products_local`. Історичні ціни у вже оформлених замовленнях (`order_items.unit_price`) не змінюються (Snapshot).
2. **Сервіс Відгуків (`Reviews`):**
   - **Ідемпотентність:** колекція `processed_events` у MongoDB з перехопленням помилки дубліката ключа (`DuplicateKey`).
   - **Реплікація:** оновлення денормалізованої назви `productName` в усіх відгуках про даний товар за допомогою `_reviews.UpdateManyAsync` та `Builders<Review>.Update.Set(r => r.ProductName, e.ProductName)`.

### 9.4. Відмовостійкість (Resilience), DLQ та Tracing

1. **Ручне підтвердження (Manual Ack / Nack):**
   - Споживачі запускаються як `BackgroundService` з `autoAck: false` та `prefetchCount: 10`.
   - При успішній обробці виконується `BasicAckAsync`.
   - При виявленні пошкодженого або невалідної схеми повідомлення (`JsonException`) викликається `BasicNackAsync(requeue: false)`, і повідомлення миттєво відправляється в DLQ без повторних циклів.
   - При тимчасових збоях (недоступність БД тощо) спрацьовує повторна публікація зі збільшенням лічильника `x-retry-count` (до 3 спроб). Після перевищення ліміту повідомлення відправляється в DLQ.
2. **Розподілене трасування (Distributed Tracing):**
   - Бібліотека `TracePropagation` впроваджує W3C заголовок `traceparent` під час публікації.
   - Споживачі створюють дочірню активність `Consumer` через `TracePropagation.StartConsumerActivity` з тегами `messaging.system = rabbitmq`, `messaging.destination.name` та `messaging.message.id`.
   - Джерело активності `Platform.Messaging` зареєстровано в `Platform.ServiceDefaults`, завдяки чому в .NET Aspire Dashboard видно безперервний ланцюг: **HTTP-запит → публікація в RabbitMQ → споживання воркером → запити до БД**.

---

## 10. Сервіс автентифікації (`Auth.Api`)

Сервіс `Services/Auth/Auth.Api` реалізує реєстрацію, вхід, видачу короткоживучих **JWT Access Token** та **Refresh Token** у `HttpOnly`-cookie (з ротацією токенів та виявленням повторного використання відкликаного токена).

### 10.1. Тестові облікові записи (Seed-дані)

Під час першого запуску `AuthDataSeeder` автоматично застосовує міграції `IdentityDb` та створює ролі `Admin` і `User` разом із двома тестовими користувачами:

| Роль | Username | Email | Пароль |
| :--- | :--- | :--- | :--- |
| **Admin** | `admin` | `admin@shop.local` | `Admin123!` |
| **User** | `demo_user` | `user@shop.local` | `User1234!` |

### 10.2. Основні ендпоінти `Auth.Api`

- `POST /auth/register` — реєстрація нового користувача (роль `User`) та видача токенів;
- `POST /auth/login` — вхід за `email` або `username` (`emailOrUserName`, `password`);
- `POST /auth/refresh-token` — оновлення Access/Refresh токенів (з cookie `refreshToken` або тіла запиту);
- `POST /auth/revoke-token` — відкликання активного Refresh Token (`[Authorize]`);
- `POST /auth/logout` — вихід і очищення `refreshToken` cookie (`[Authorize]`);
- `GET /auth/me` — профіль поточного авторизованого користувача (`[Authorize]`).

#### Приклад входу (curl)
```bash
curl -X POST "http://localhost:5095/auth/login" \
  -H "Content-Type: application/json" \
  -d '{
    "emailOrUserName": "admin@shop.local",
    "password": "Admin123!"
  }'
```

### 10.3. Duende IdentityServer (OAuth 2.0 / OIDC)

`Platform.IdentityServer` (`https://localhost:5005`) забезпечує централізовану видачу токенів і міжсервісну авторизацію:
- **Клієнти:** `postman` (Auth Code), `swagger` (Public PKCE), `aggregator_service` (Client Credentials для `orders_api`, `products_api`, `payments_api`).
- **Користувачі / ролі:** `admin` (`Admin`), `manager` (`Manager`), `alice` (`User`), `guest` (`Guest`).

### 10.4. Keycloak, Pulumi IaC та матриця прав

Keycloak піднімається через Aspire (`http://localhost:8080`, realm `DevRealmDrivers`), а конфігурація керується через Pulumi (`infra/keycloak/`):

```bash
cd infra/keycloak
pulumi preview
pulumi up
```

Мікросервіси перевіряють дозволи через `[RequirePermission("...")]` (`PermissionAuthorizationHandler`):

| Дозвіл | Ролі |
| :--- | :--- |
| `orders:read` / `orders:create` | `admin`, `manager`, `user` / `admin`, `user` |
| `orders:update`, `orders:approve` / `orders:delete` | `admin`, `manager` / `admin` |
| `products:read` / `products:create`, `products:delete` | усі 4 ролі / `admin` |
| `products:update`, `products:publish` | `admin`, `manager` |
| `payments:read`, `payments:process`, `payments:refund` | лише `admin` |

---

## 11. Розгортання в Kubernetes (`Aspir8` та ручні маніфести)

Платформа підтримує два способи розгортання у Kubernetes:
1. **Автоматичний (`aspirate`):** маніфести всієї платформи генеруються з `Platform.AppHost` у `Platform.AppHost/aspirate-output/` (`aspirate init`, `aspirate generate`, `aspirate apply`).
2. **Ручний (`deploy/k8s/`):** багатоетапні `Dockerfile` для `Catalog.Api` та `Platform.ApiGateway`, `Deployment` (`replicas: 2`, `livenessProbe: /health/live`, `readinessProbe: /health/ready`), `ClusterIP` `Service` та `ConfigMap` (`services__<service>__http__0`).

Секрети не зберігаються в репозиторії й створюються командами `kubectl create secret` перед застосуванням маніфестів (інструкції див. у [deploy/k8s/README.md](deploy/k8s/README.md)).


