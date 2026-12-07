# Навантажувальне та інтеграційне тестування (`load-tests/`)

Ця директорія містить набір скриптів для автоматизованої верифікації працездатності (smoke-тестування), перевірки горизонтального масштабування (HPA) та порівняльного бенчмаркінгу продуктивності банківської платформи в усіх трьох варіантах розгортання:
* **Lab 2 (Моноліт):** `docker-compose.yml` (порт `8080`)
* **Lab 3 (Мікросервіси):** `docker-compose.microservices.yml` (порт `8080`)
* **Lab 4 (Kubernetes / K3s):** кластер у просторі імен `banking` (порт `30080`)

---

## Огляд файлів

| Файл | Інструмент | Призначення |
| :--- | :--- | :--- |
| **`smoke-test.sh`** | `bash`, `curl`, `python3` | Швидка функціональна перевірка health-ендпоінтів, ізоляції безпеки (`/internal/*`), автентифікації, переказів та асинхронних сповіщень через RabbitMQ. |
| **`benchmark.js`** | `k6` | Навантажувальний тест із двома профілями: `compare` (стабільне навантаження 25 VU для Lab 3) та `hpa` (пікове навантаження до 60 VU для перевірки автоскейлінгу в K3s). |
| **`identical-workload.js`** | `k6` | Тест із фіксованою інтенсивністю запитів (`constant-arrival-rate`: $20\text{ ітерацій/с}$), ізольованим пулом із 16 користувачів та перевіркою ідемпотентності для об'єктивного порівняння архітектур. |
| **`run-identical-suite.sh`** | `bash`, `k6`, `python3` | Автоматизований оркестратор, який почергово піднімає Lab 3 Monolith, Lab 3 Microservices та Lab 4 Kubernetes, проганяє `identical-workload.js` і генерує зведену таблицю `results/comparison.md`. |

---

## Передумови та встановлення залежностей

Для запуску тестів на Ubuntu VM мають бути встановлені `curl`, `python3` та **`k6`**:

```bash
sudo gpg -k
curl -fsSL https://dl.k6.io/key.gpg | sudo gpg --dearmor -o /usr/share/keyrings/k6-archive-keyring.gpg
echo "deb [signed-by=/usr/share/keyrings/k6-archive-keyring.gpg] https://dl.k6.io/deb stable main" | sudo tee /etc/apt/sources.list.d/k6.list
sudo apt-get update && sudo apt-get install -y k6
```

> **Примітка щодо тестових даних:** Скрипти `smoke-test.sh` та `benchmark.js` використовують попередньо створених демо-користувачів (`alice@onlinebanking.local` та `bob@onlinebanking.local` з паролем `Client#2026!`). Перед їхнім запуском переконайтеся, що увімкнено початкове заповнення БД (`DB_SEED_ON_STARTUP=true` для Docker Compose або `Database__SeedOnStartup=true` для подам у Kubernetes). Скрипт `identical-workload.js` реєструє власних користувачів динамічно.

---

## Детальний опис та запуск скриптів

### 1. `smoke-test.sh` — Функціональний Smoke-тест

Виконує послідовну наскрізну перевірку бізнес-ланцюжка:
1. Перевіряє HTTP `200 OK` на `/health` та `/worker-health` (для моноліту) або на `/health/{clients,accounts,transactions,notifications}` (для мікросервісів і K8s).
2. Перевіряє, що зовнішній доступ до внутрішніх маршрутів `/internal/*` заблоковано на рівні Nginx Gateway (`403 Forbidden`).
3. Виконує вхід під обліковими записами `alice` та `bob` (`POST /api/v1/auth/login`) і отримує JWT-токени.
4. Отримує рахунки користувачів (`GET /api/v1/accounts`) та виконує грошовий переказ із заголовком `Idempotency-Key` (`POST /api/v1/transactions/transfers`).
5. Після паузи (2 с) перевіряє доставку сповіщення отримувачу через RabbitMQ (`GET /api/v1/notifications`) та оновлення фінансових агрегатів (`GET /api/v1/accounts/{id}/aggregates`).

**Параметри середовища:**
* `BASE_URL` — базова адреса шлюзу (за замовчуванням `http://localhost:8080`).
* `ARCH` — режим перевірки: `monolith`, `microservices` або `k8s` (за замовчуванням `microservices`).

**Приклади запуску:**
```bash
chmod +x load-tests/smoke-test.sh

# Перевірка Kubernetes (Lab 4)
BASE_URL=http://localhost:30080 ARCH=k8s ./load-tests/smoke-test.sh

# Перевірка мікросервісів Docker Compose (Lab 3)
BASE_URL=http://localhost:8080 ARCH=microservices ./load-tests/smoke-test.sh

# Перевірка моноліту (Lab 2)
BASE_URL=http://localhost:8080 ARCH=monolith ./load-tests/smoke-test.sh
```

---

### 2. `benchmark.js` — Навантажувальний тест та перевірка HPA

Скрипт на базі `k6`, який імітує змішаний трафік віртуальних користувачів (VU):
* **40%** — читання агрегатів рахунку (`GET /api/v1/accounts/{id}/aggregates`);
* **35%** — виконання міжрахункових переказів (`POST /api/v1/transactions/transfers`);
* **25%** — читання вхідних сповіщень (`GET /api/v1/notifications`).

**Параметри середовища:**
* `BASE_URL` — адреса цільового середовища (за замовчуванням `http://localhost:8080`).
* `PROFILE` — сценарій навантаження:
  * `compare` *(за замовчуванням)* — 10 с розгін до 25 VU $\rightarrow$ 40 с стабільне навантаження 25 VU $\rightarrow$ 10 с спад (поріг `p(95) < 500ms`).
  * `hpa` — агресивний розгін до 60 VU протягом 2 хв 35 с без пауз `sleep()`, щоб навантажити CPU пода `transaction-service` вище `50%` і спровокувати спрацювання Horizontal Pod Autoscaler у Kubernetes.

**Приклади запуску:**
```bash
# Тест автоскейлінгу HPA у Kubernetes (паралельно можна спостерігати: sudo kubectl get hpa,pods -n banking -w)
k6 run -e BASE_URL=http://localhost:30080 -e PROFILE=hpa load-tests/benchmark.js

# Тест продуктивності в Docker Compose
k6 run -e BASE_URL=http://localhost:8080 -e PROFILE=compare load-tests/benchmark.js
```

---

### 3. `identical-workload.js` — Бенчмарк в ідентичних умовах (Open-Model)

Розроблений для чесного архітектурного порівняння моноліту, мікросервісів у Compose та мікросервісів у Kubernetes:
* **Відкрита модель (`constant-arrival-rate`):** генерує рівно **$20\text{ повних бізнес-циклів на секунду}$** ($1\,200$ ітерацій за $60\text{ с}$) незалежно від затримок відповіді сервера, що виключає ефект «природного гальмування» при деградації продуктивності.
* **Відсутність блокувань на одному рядку БД:** на етапі `setup()` автоматично реєструє пул із `POOL_SIZE` (за замовчуванням `16`) окремих користувачів та створює їм рахунки з початковим балансом $10\,000\text{ UAH}$.
* **Перевірка ідемпотентності:** у кожній 5-й ітерації (20% транзакцій) повторно надсилає ідентичний запит переказу з тим самим `Idempotency-Key`, вимірюючи окрему метрику `idempotency_replay_ms`.

**Параметри середовища:**
* `BASE_URL` — цільовий URL (за замовчуванням `http://localhost:8080`).
* `RATE` — кількість бізнес-ітерацій за секунду (за замовчуванням `20`).
* `POOL_SIZE` — кількість ізольованих тестових акаунтів (за замовчуванням `16`).

**Приклад запуску:**
```bash
k6 run -e BASE_URL=http://localhost:30080 -e RATE=20 -e POOL_SIZE=16 load-tests/identical-workload.js
```

---

### 4. `run-identical-suite.sh` — Автоматизований порівняльний прогін

Повністю автоматизує збір порівняльних метрик для звіту, почергово запускаючи всі три архітектури на одній VM без взаємного впливу на ресурси CPU/RAM:
1. Зупиняє `k3s`, піднімає **Lab 3 Monolith** (`docker-compose.yml`), чекає готовності `/health`, виконує `identical-workload.js`, зберігає звіт у `load-tests/results/monolith.json` та видаляє контейнери.
2. Піднімає **Lab 3 Microservices** (`docker-compose.microservices.yml`), виконує `identical-workload.js`, зберігає результат у `load-tests/results/microservices-compose.json` та зупиняє стек.
3. Запускає службу `k3s`, очікує готовності всіх подів у просторі імен `banking`, встановлює базову кількість реплік `transaction-service=1`, виконує `identical-workload.js` на порту `30080` та зберігає результат у `load-tests/results/kubernetes-k3s.json`.
4. Генерує зведену Markdown-таблицю у файлі **`load-tests/results/comparison.md`** (RPS, середня затримка, `p50`, `p95`, затримка переказів, затримка повторних ідемпотентних запитів та відсоток помилок).

**Запуск:**
```bash
chmod +x load-tests/run-identical-suite.sh
./load-tests/run-identical-suite.sh
```