# Лабораторна робота №4: Деплой та оркестрація мікросервісів у Kubernetes (K3s) на Azure

Цей документ описує повний цикл розгортання мікросервісної банківської платформи у кластері **K3s** на віртуальній машині **Azure VM**, налаштування мережевої взаємодії, вирішення інфраструктурних проблем під час деплою, автоматичне горизонтальне масштабування (HPA) та результати навантажувального тестування.

---

## 1. Архітектура розгортання

На відміну від Лабораторної роботи №3 (де сервіси запускалися через Docker Compose на одному хості з використанням вбудованого DNS `127.0.0.11`), у Лабораторній роботі №4 система перенесена в оркестратор **Kubernetes (K3s)** у виділений простір імен `banking`.

### Компоненти кластера (`namespace: banking`)

1. **Рівень збереження даних та брокер повідомлень (`01-databases-rabbitmq.yaml`):**
   * `postgres-clients` (`ClusterIP :5432`) — база даних `online_banking_clients`.
   * `postgres-accounts` (`ClusterIP :5432`) — база даних `online_banking_accounts`.
   * `postgres-transactions` (`ClusterIP :5432`) — база даних `online_banking_transactions`.
   * `postgres-notifications` (`ClusterIP :5432`) — база даних `online_banking_notifications`.
   * `rabbitmq` (`ClusterIP :5672, :15672`) — брокер подій (`onlinebanking.events`) для асинхронної доставки повідомлень за патерном Transactional Outbox.
2. **Мікросервіси бізнес-логіки (.NET 8, `02-microservices.yaml`):**
   * `client-service` (`ClusterIP :8080`) — автентифікація, JWT-токени, профілі клієнтів.
   * `account-service` (`ClusterIP :8080`) — керування рахунками, балансами та агрегатами.
   * `transaction-service` (`ClusterIP :8080`) — обробка переказів, перевірка `Idempotency-Key`, публікація подій у Outbox.
   * `notification-service` (`ClusterIP :8080`) — фоновий консьюмер черг RabbitMQ та збереження сповіщень.
3. **Шлюз та клієнтський інтерфейс (`03-gateway-frontend.yaml`):**
   * `frontend` (`ClusterIP :80`) — SPA-додаток на React (зібраний з `VITE_API_BASE_URL=/`).
   * `gateway` (`NodePort :8080 -> 30080`) — зворотний проксі на базі Nginx, який маршрутизує `/api/v1/*` та `/health/*` до відповідних мікросервісів, блокує зовнішній доступ до `/internal/*` (`403 Forbidden`) та віддає статику `frontend`.
4. **Автомасштабування (`04-hpa.yaml`):**
   * `transaction-service-hpa` (`autoscaling/v2`) — автоматично масштабує кількість реплік `transaction-service` від `1` до `4` при перевищенні середнього завантаження CPU понад `50%`.

---

## 2. Підготовка образів та CI/CD (GHCR)

Контейнерні образи збираються автоматично через **GitHub Actions** і публікуються в **GitHub Container Registry (`ghcr.io/mechano1d/...`)** із тегом, що відповідає короткому SHA коміту (наприклад, `:8488ddf`).

Для успішного завантаження образів вузлом K3s без додаткових `imagePullSecrets`:
* Усі 6 пакетів (`client-service`, `account-service`, `transaction-service`, `notification-service`, `frontend`, `gateway-microservices`) переведені у статус **Public** у налаштуваннях GitHub Packages.
* У маніфестах `02-microservices.yaml` та `03-gateway-frontend.yaml` тег `:latest` замінено на актуальний SHA збірки (`:8488ddf`).

---

## 3. Покроковий процес деплою

### Крок 1: Створення простору імен та конфігурації
```bash
sudo kubectl create namespace banking --dry-run=client -o yaml | sudo kubectl apply -f -
sudo kubectl apply -f infra/k8s/00-namespace-config.yaml -n banking
```

### Крок 2: Розгортання баз даних, RabbitMQ та міграцій
```bash
sudo kubectl apply -f infra/k8s/01-databases-rabbitmq.yaml -n banking

# Очікування готовності подів PostgreSQL
for svc in clients accounts transactions notifications; do
  sudo kubectl wait --for=condition=ready pod -l app=postgres-${svc} -n banking --timeout=90s
done

# Застосування SQL-міграцій Lab 3 до кожної ізольованої БД
for svc in clients accounts transactions notifications; do
  sudo kubectl exec -i -n banking deploy/postgres-${svc} -- \
    psql -v ON_ERROR_STOP=1 -U banking_user -d online_banking_${svc} \
    < docs/database/lab3-${svc}-migrations.sql
done
```

### Крок 3: Розгортання мікросервісів, шлюзу, фронтенду та HPA
```bash
sudo kubectl apply -f infra/k8s/02-microservices.yaml -n banking
sudo kubectl apply -f infra/k8s/03-gateway-frontend.yaml -n banking
sudo kubectl apply -f infra/k8s/04-hpa.yaml -n banking
```

### Крок 4: Перевірка стану кластера
```bash
sudo kubectl get pods,svc,hpa -n banking
```
Усі 11 подів повинні мати статус `1/1 Running`, а `transaction-service-hpa` — відображати поточне споживання CPU (наприклад, `2%/50%`).

---

## 4. Виявлені проблеми під час деплою та їх вирішення

Під час перенесення інфраструктури з Docker Compose у K3s було діагностовано та усунуто низку проблем:

| № | Проблема / Симптом | Причина | Рішення |
|---|---|---|---|
| 1 | `ImagePullBackOff` (`not found`) на всіх 6 прикладних подах | Маніфести посилалися на тег `:latest`, тоді як CI/CD публікував образи з тегом коміту `:8488ddf`. | Оновлено теги в `02-microservices.yaml` та `03-gateway-frontend.yaml` на `:8488ddf`. |
| 2 | `rabbitmq` застряг у стані `0/1 Running` | Стандартний таймаут `readinessProbe` (1 сек) замалий для запуску Erlang VM (`rabbitmq-diagnostics -q ping`). | Збільшено `timeoutSeconds` до `10` секунд для `readinessProbe` у `deployment/rabbitmq`. |
| 3 | `502 Bad Gateway` та помилки `could not be resolved (3: Host not found)` у логах `gateway` | Nginx використовував Docker DNS `127.0.0.11` та короткі імена сервісів, які CoreDNS у K3s не резолвить без повного домену. | Конфігурацію Nginx переведено на шаблони (`/etc/nginx/templates/default.conf.template`) зі змінними `NGINX_DNS_RESOLVER=10.43.0.10` та `SERVICE_DOMAIN_SUFFIX=.banking.svc.cluster.local`. |
| 4 | Помилка парсингу `04-hpa.yaml` (`mapping values are not allowed`) | Порушення відступів YAML у секції `spec` та `metrics`. | Вирівняно структуру маніфесту `HorizontalPodAutoscaler` (`autoscaling/v2`). |
| 5 | Неможливість підключення з іншого ПК до порту `80` VM | Сервіс `gateway` відкрито через `NodePort 30080`, а в Azure NSG не відкриті вхідні порти `80` / `30080` (та відсутній `Ingress` для Traefik). | Відкрито порт `30080` (або `80` через `Ingress` до `gateway:8080`) у правилах мережевої безпеки Azure VM. |
| 6 | Помилка `401 Unauthorized` для тестових користувачів (`alice`, `bob`) | У production-маніфестах встановлено `Database__SeedOnStartup="false"`, тому демо-акаунти не створювалися автоматично. | Для тестування увімкнено `Database__SeedOnStartup=true` на `client-service` та `account-service`, або використано динамічну реєстрацію через `/api/v1/auth/register`. |

---

## 5. Параметризація Nginx Gateway для Docker та Kubernetes

Щоб один і той самий образ шлюзу працював без змін у Docker Compose та Kubernetes, у `gateway/Dockerfile.microservices` використано вбудований механізм `envsubst` офіційного образу Nginx:

* **Значення за замовчуванням (для Docker Compose):**
  ```dockerfile
  ENV NGINX_DNS_RESOLVER=127.0.0.11
  ENV SERVICE_DOMAIN_SUFFIX=""
  ```
* **Значення у Kubernetes (`03-gateway-frontend.yaml`):**
  ```yaml
  env:
    - name: NGINX_DNS_RESOLVER
      value: "10.43.0.10"
    - name: SERVICE_DOMAIN_SUFFIX
      value: ".banking.svc.cluster.local"
  ```

---

## 6. Верифікація та навантажувальне тестування

### 6.1. Функціональний Smoke-тест (`load-tests/smoke-test.sh`)
Перевіряє:
* Доступність усіх 4 мікросервісів через шлюз (`GET /health/{clients,accounts,transactions,notifications}` $\rightarrow$ `200 OK`).
* Ізоляцію внутрішніх маршрутів (`GET /internal/...` $\rightarrow$ `403 Forbidden`).
* Автентифікацію клієнтів (`POST /api/v1/auth/login`), переказ коштів з ключем ідемпотентності (`POST /api/v1/transactions/transfers`), асинхронне створення сповіщень через RabbitMQ (`GET /api/v1/notifications`) та оновлення агрегатів рахунку.

### 6.2. Тест горизонтального масштабування HPA (`load-tests/benchmark.js`)
Запуск профілю `hpa` створює навантаження до `60` віртуальних користувачів:
```bash
k6 run -e BASE_URL=http://localhost:30080 -e PROFILE=hpa load-tests/benchmark.js
```
Під час тесту завантаження CPU пода `transaction-service` перевищує поріг `50%`, після чого контролер HPA автоматично збільшує кількість реплік з `1` до `4`, розподіляючи трафік між новими подами.

### 6.3. Порівняння всіх архітектур в однакових умовах (`load-tests/run-identical-suite.sh`)
Скрипт `identical-workload.js` використовує відкриту модель навантаження (`constant-arrival-rate` — `20` повних бізнес-циклів на секунду протягом `60` секунд із пулом із 16 ізольованих користувачів та перевіркою 20% повторних ідемпотентних запитів) і послідовно тестує:
1. **Lab 3 Monolith** (`docker-compose.yml`, порт `8080`)
2. **Lab 3 Microservices** (`docker-compose.microservices.yml`, порт `8080`)
3. **Lab 4 Microservices на K3s** (порт `30080`)

Результати автоматично агрегуються у зведену таблицю `load-tests/results/comparison.md` за метриками RPS, середньої затримки, `p50`, `p95`, часу виконання переказів та відсотка помилок.