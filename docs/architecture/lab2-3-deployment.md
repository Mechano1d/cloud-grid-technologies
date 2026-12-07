# Лабораторні роботи №2–3: Розгортання моноліту та перехід до мікросервісної архітектури (Docker Compose)

Цей документ описує еволюцію розгортання банківської платформи на віртуальній машині **Azure VM**: від монолітного застосунку з єдиною базою даних (**Лабораторна робота №2**) до розподіленої мікросервісної архітектури з ізольованими сховищами, асинхронним обміном подіями через RabbitMQ та API-шлюзом Nginx (**Лабораторна робота №3**).

---

## 1. Лабораторна робота №2: Монолітна архітектура (`docker-compose.yml`)

На етапі Лабораторної роботи №2 вся бізнес-логіка (клієнти, рахунки, транзакції, сповіщення) зосереджена в єдиному вебзастосунку .NET 8, який працює зі спільною базою даних PostgreSQL та фоновим обробником задач.

### 1.1. Компоненти стеку (`docker-compose.yml`)

* **`postgres` (`:5432`)** — єдина реляційна база даних PostgreSQL для всіх доменних сутностей (користувачі, рахунки, історія транзакцій, журнали аудиту та сповіщення).
* **`banking-api` / `monolith` (`:8080`)** — монолітний ASP.NET Core сервіс, що обслуговує REST API (`/api/v1/*`), керує ACID-транзакціями безпосередньо на рівні спільної БД та надає ендпоінт перевірки стану `/health`.
* **`background-worker` (або вбудований HostedService)** — фоновий процес для обробки черг сповіщень і періодичних агрегацій (`/worker-health`).
* **`frontend` / `gateway` (`:8080`)** — клієнтський інтерфейс React та проксі-сервер, що приймає зовнішній трафік на порту `8080`.

### 1.2. Запуск та перевірка моноліту

```bash
# Налаштування змінних середовища
export POSTGRES_PASSWORD="BankingPass2026"
export JWT_SECRET_KEY="SuperSecretJwtKeyForOnlineBanking2026!"
export DB_SEED_ON_STARTUP=true

# Збірка та запуск контейнерів у фоновому режимі
docker compose -f docker-compose.yml up -d --build

# Перевірка працездатності API та фонового воркера
curl -i http://localhost:8080/health
curl -i http://localhost:8080/worker-health
```

### 1.3. Переваги та обмеження етапу Lab 2

* **Переваги:** простота локального розгортання, атомарність фінансових операцій через локальні транзакції БД, мінімальні накладні витрати на мережеву серіалізацію.
* **Обмеження:** неможливість незалежного масштабування найбільш навантаженого модуля переказів без дублювання всього моноліту; спільна точка відмови на рівні єдиної БД; блокування рядків у спільних таблицях при високій конкурентності запитів.

---

## 2. Лабораторна робота №3: Декомпозиція на мікросервіси (`docker-compose.microservices.yml`)

У Лабораторній роботі №3 моноліт розділено за принципами Domain-Driven Design (DDD) на 4 автономні мікросервіси за патерном **Database-per-Service**, зі збереженням зворотньої сумісності клієнтського API (`/api/v1/*`).

### 2.1. Компоненти мікросервісного стеку (`docker-compose.microservices.yml`)

1. **Ізольовані бази даних PostgreSQL (4 окремі інстанси):**
   * `postgres-clients` (`online_banking_clients`) — облікові дані, ролі, профілі та статуси клієнтів.
   * `postgres-accounts` (`online_banking_accounts`) — банківські рахунки, IBAN, валюти, баланси та агрегати.
   * `postgres-transactions` (`online_banking_transactions`) — реєстр транзакцій, таблиця ідемпотентності (`Idempotency-Key`) та таблиця `OutboxMessages`.
   * `postgres-notifications` (`online_banking_notifications`) — вхідні сповіщення користувачів та історія доставки.

2. **Брокер повідомлень:**
   * `rabbitmq` (`:5672`, панель керування `:15672`) — забезпечує гарантовану асинхронну доставку доменних подій (наприклад, `TransferCompleted`) через exchange `onlinebanking.events`.

3. **Мікросервіси (.NET 8):**
   * `client-service` (`:8080`) — автентифікація (JWT) та внутрішній ендпоінт перевірки статусу клієнта (`/internal/clients/{id}/status`).
   * `account-service` (`:8080`) — операції списання/зарахування коштів та розрахунок фінансових агрегатів (`/api/v1/accounts/{id}/aggregates`).
   * `transaction-service` (`:8080`) — оркестрація грошових переказів, перевірка валідності клієнта та рахунків, запис подій у Transactional Outbox.
   * `notification-service` (`:8080`) — підписник RabbitMQ, який формує сповіщення для отримувача переказу.

4. **API Gateway та Frontend:**
   * `gateway` (`:8080`) — Nginx, налаштований на маршрутизацію запитів до відповідних мікросервісів із використанням вбудованого Docker DNS (`resolver 127.0.0.11 valid=10s;`) та блокуванням прямого зовнішнього доступу до `/internal/*` (`return 403;`).
   * `frontend` (`:80`) — SPA-клієнт на React.

### 2.2. Бюджети ресурсів для коректного порівняння

Для об'єктивного порівняння продуктивності між Lab 2 (Моноліт) та Lab 3 (Мікросервіси) в обох файлах Compose встановлено ідентичні сумарні ліміти апаратних ресурсів:
* **Сумарний ліміт CPU:** $4.50\text{ vCPU}$
* **Сумарний ліміт RAM:** $2176\text{ MB}$

---

## 3. Покроковий процес розгортання Lab 3

### Крок 1: Підготовка змінних середовища та запуск інфраструктури

```bash
export POSTGRES_PASSWORD="BankingPass2026"
export RABBITMQ_PASSWORD="RabbitPass2026"
export JWT_SECRET_KEY="SuperSecretJwtKeyForOnlineBanking2026!"
export INTERNAL_API_KEY="InternalServiceKey2026!"
export DB_SEED_ON_STARTUP=true

# Збірка та запуск усіх 11 контейнерів мікросервісного стеку
docker compose -f docker-compose.microservices.yml up -d --build
```

### Крок 2: Застосування SQL-міграцій до кожної ізольованої бази даних

На відміну від моноліту, де міграції виконувалися для однієї БД, у Lab 3 схема розділена на 4 незалежні скрипти:

```bash
for svc in clients accounts transactions notifications; do
  docker compose -f docker-compose.microservices.yml exec -T postgres-${svc} \
    psql -v ON_ERROR_STOP=1 -U banking_user -d online_banking_${svc} \
    < docs/database/lab3-${svc}-migrations.sql
done
```

### Крок 3: Перевірка маршрутизації Gateway та ізоляції безпеки

```bash
# Перевірка health-ендпоінтів кожного мікросервісу через Nginx Gateway
curl -i http://localhost:8080/health/clients
curl -i http://localhost:8080/health/accounts
curl -i http://localhost:8080/health/transactions
curl -i http://localhost:8080/health/notifications

# Перевірка блокування внутрішнього API ззовні (очікується HTTP 403 Forbidden)
curl -i http://localhost:8080/internal/clients/11111111-1111-1111-1111-111111111102/status
```

### Крок 4: Ручне горизонтальне масштабування у Docker Compose

У межах Lab 3 перевіряється здатність мікросервісів масштабуватися без зміни конфігурації шлюзу (завдяки динамічному DNS-резолвінгу в Nginx через змінні `set $upstream ...`):

```bash
# Масштабування сервісу транзакцій до 3 реплік
DB_SEED_ON_STARTUP=true docker compose -f docker-compose.microservices.yml up -d --scale transaction-service=3
```

---

## 4. Типові проблеми при переході з Lab 2 на Lab 3 та їх вирішення

| № | Проблема | Причина | Рішення |
|---|---|---|---|
| 1 | Помилка `502 Bad Gateway` при масштабуванні `--scale transaction-service=3` | Статичний `proxy_pass http://transaction-service:8080;` кешує IP-адресу першого контейнера під час старту Nginx. | Використано змінну `set $tx_upstream http://transaction-service:8080;` та директиву `resolver 127.0.0.11 valid=10s;`. |
| 2 | Дублювання списання коштів при повторних запитах клієнта | Мережеві таймаути між сервісами при розподілених викликах. | Впроваджено обов'язковий заголовок `Idempotency-Key` у `transaction-service` зі збереженням стану операції в БД. |
| 3 | Втрата подій сповіщень при тимчасовій недоступності RabbitMQ | Пряма публікація в брокер після коміту в БД не є атомарною. | Реалізовано патерн **Transactional Outbox** у `postgres-transactions` із фоновим ретранслятором у RabbitMQ. |
| 4 | Несанкціонований доступ до сервісних ендпоінтів | Мікросервіси обмінюються службовими даними через `/internal/*`. | На рівні Nginx Gateway запити до `/internal/*` блокуються (`403`), а між сервісами перевіряється заголовок `X-Internal-Api-Key`. |

---

## 5. Навантажувальне тестування та порівняння Lab 2 vs Lab 3

Для перевірки функціональної еквівалентності та вимірювання продуктивності використовуються уніфіковані тести з директорії `load-tests/`:

1. **Функціональний Smoke-тест (`load-tests/smoke-test.sh`):**
   ```bash
   # Для моноліту (Lab 2)
   BASE_URL=http://localhost:8080 ARCH=monolith ./load-tests/smoke-test.sh

   # Для мікросервісів (Lab 3)
   BASE_URL=http://localhost:8080 ARCH=microservices ./load-tests/smoke-test.sh
   ```
2. **Бенчмарк у рівних умовах (`load-tests/identical-workload.js`):**
   Виконує потік із $20\text{ запитів/сек}$ (читання агрегатів, виконання переказів між 16 ізольованими акаунтами, повтор 20% запитів із тим самим `Idempotency-Key`, читання сповіщень).
   * **Моноліт (Lab 2)** демонструє нижчу затримку на одиночних запитах завдяки відсутності міжсервісних HTTP-викликів.
   * **Мікросервіси (Lab 3)** мають дещо вищу базову затримку на один переказ через мережеві переходи (`gateway` $\rightarrow$ `transaction-service` $\rightarrow$ `account-service` / `client-service` $\rightarrow$ `RabbitMQ`), проте дозволяють точково масштабувати вузькі місця (`--scale transaction-service=3`) та ізолюють навантаження на бази даних, що стало основою для переходу до автоматичного оркестрування в **Kubernetes (Lab 4)**.