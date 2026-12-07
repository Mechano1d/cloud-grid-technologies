# Лабораторна робота №4: DevOps, CI/CD, моніторинг та експлуатація (Ops)

Цей документ узагальнює інженерні та експлуатаційні (Ops) практики, налаштовані для життєвого циклу мікросервісної банківської платформи: автоматизацію збірки контейнерів у **GitHub Actions**, керування образами в **GHCR**, спостережуваність кластера **K3s** через **Prometheus та Grafana**, керування ресурсами, мережеву безпеку та автоматизацію тестування.

---

## 1. CI/CD та керування артефактами (GitHub Actions + GHCR)

Для усунення ручної збірки контейнерів на віртуальній машині налаштовано безперервну інтеграцію на базі **GitHub Actions** (`.github/workflows/publish-containers.yml`).

### 1.1. Конвеєр збірки (`Build and Publish Containers`)
* **Тригери запуску:** автоматичний запуск при `push` у гілку `main` або ручний запуск через `workflow_dispatch`.
* **Матрична збірка (Matrix Build):** паралельна збірка та публікація всіх 6 прикладних образів мікросервісного стеку (а також образів моноліту):
  * `ghcr.io/mechano1d/client-service`
  * `ghcr.io/mechano1d/account-service`
  * `ghcr.io/mechano1d/transaction-service`
  * `ghcr.io/mechano1d/notification-service`
  * `ghcr.io/mechano1d/frontend` (з передачею build-аргументу `VITE_API_BASE_URL=/`)
  * `ghcr.io/mechano1d/gateway-microservices` (на базі `gateway/Dockerfile.microservices`)
* **Тегування образів:** кожен образ отримує детермінований тег за 7-символьним хешем коміту Git (наприклад, `:8488ddf`) для відтворюваності розгортань, а також тег `:latest` для гілки `main`.

### 1.2. Публікація в GitHub Container Registry (GHCR)
* Образи зберігаються у реєстрі `ghcr.io/mechano1d/*` та переведені у статус **Public**, що дозволяє вузлам K3s виконувати `crictl pull` без необхідності ротації секретів `imagePullSecrets` у кластері.
* Уніфікація конфігурації шлюзу (`gateway`) через `/etc/nginx/templates/default.conf.template` та змінні `NGINX_DNS_RESOLVER` / `SERVICE_DOMAIN_SUFFIX` дозволила використовувати **один незмінний артефакт** як у Docker Compose, так і в Kubernetes.

---

## 2. Спостережуваність та моніторинг (Prometheus & Grafana)

Для контролю стану кластера K3s, споживання апаратних ресурсів та підтвердження роботи автомасштабування налаштовано стек моніторингу на базі **Prometheus** та **Grafana** (доступний через `NodePort` `:30300`).

### 2.1. Збір метрик (Prometheus + kube-state-metrics + cAdvisor)
* **Метрики контейнерів (cAdvisor / Kubelet):** збір у реальному часі споживання процесорного часу (`container_cpu_usage_seconds_total`), оперативної пам'яті (`container_memory_working_set_bytes`) та мережевого трафіку (`container_network_receive_bytes_total` / `transmit`) для кожного пода в просторі імен `banking`.
* **Метрики стану Kubernetes (`kube-state-metrics`):** моніторинг кількості активних реплік Deployment, статусів подів (`Running`, `Ready`, `ImagePullBackOff`), перезапусків контейнерів та стану об'єктів `HorizontalPodAutoscaler`.
* **Metrics Server у K3s:** забезпечує API `metrics.k8s.io`, необхідне для роботи команд `kubectl top pods` та прийняття рішень контролером HPA.

### 2.2. Візуалізація в Grafana (`http://<VM_PUBLIC_IP>:30300`)
У Grafana використовуються дашборди моніторингу кластера (`Kubernetes / Compute Resources / Namespace (Pods)` та `Kubernetes / Compute Resources / Workload`):
* **Фільтрація за простором імен `banking`:** ізольований перегляд навантаження на `transaction-service`, `account-service`, `client-service`, `notification-service`, `gateway`, `rabbitmq` та 4 екземпляри `postgres-*`.
* **Контроль CPU Throttling та Memory Limits:** перевірка того, що поди не впираються у жорсткі ліміти пам'яті (`OOMKilled`) та мають достатній запас CPU для обробки піків.
* **Підтвердження роботи HPA:** на графіках CPU Usage та кількості реплік чітко фіксується момент перевищення порогу `50%` на `transaction-service`, запуск додаткових подів (масштабування від `1` до `4` реплік) та подальше зниження середнього завантаження CPU на кожен окремий под.

---

## 3. Оркестрація надійності та керування ресурсами в K3s

### 3.1. Квоти ресурсів (`requests` та `limits`)
Для всіх компонентів у маніфестах `01-databases-rabbitmq.yaml`, `02-microservices.yaml` та `03-gateway-frontend.yaml` задано гранульовані обмеження CPU та пам'яті:
* Забезпечує планувальнику Kubernetes (`kube-scheduler`) коректний розподіл навантаження на вузлі `vm-banking-app`.
* Надає контролеру `transaction-service-hpa` базову точку відліку (`resources.requests.cpu`) для обчислення відсоткової утилізації CPU (`averageUtilization: 50`).

### 3.2. Перевірки життєздатності та готовності (Probes)
* **RabbitMQ (`readinessProbe`):** налаштовано перевірку `rabbitmq-diagnostics -q ping` зі збільшеним `timeoutSeconds: 10` (замість стандартної 1 секунди), що запобігає хибним перезапускам брокера під час ініціалізації Erlang VM.
* **Мікросервіси та Gateway:** перевірки готовності гарантують, що `Service` у Kubernetes спрямовує трафік лише на ті поди, які завершили ініціалізацію підключень до PostgreSQL та RabbitMQ.

### 3.3. Горизонтальне автомасштабування (HPA v2)
Маніфест `infra/k8s/04-hpa.yaml` (`autoscaling/v2`) автоматизує еластичність найбільш навантаженого сервісу:
* **Ціль:** `Deployment/transaction-service` у просторі імен `banking`.
* **Діапазон масштабування:** `minReplicas: 1` $\rightarrow$ `maxReplicas: 4`.
* **Метрика:** `Resource` $\rightarrow$ `cpu` (`averageUtilization: 50`).
* **Динамічна балансировка в Gateway:** завдяки налаштуванню `resolver 10.43.0.10 valid=10s` та використанню змінних у `proxy_pass` Nginx автоматично виявляє нові IP-адреси подів `transaction-service` у CoreDNS протягом 10 секунд після їхнього запуску.

---

## 4. Мережева безпека та керування інфраструктурою Azure

* **Ізоляція середовища (`Namespace`):** усі ресурси застосунку відокремлені від системних компонентів кластера (`kube-system`) у просторі імен `banking`.
* **Керування секретами (`ConfigMap` & `Secret`):** чутливі параметри (паролі БД, облікові дані RabbitMQ, `JWT_SECRET_KEY`, `INTERNAL_API_KEY`) винесені з коду та маніфестів Deployment у `banking-secrets` і `banking-config`.
* **Захист периметра (Azure NSG + Nginx Gateway):**
  * На рівні фаєрволу Azure VM (Network Security Group) відкрито лише необхідні зовнішні порти (`22` для SSH, `30080` / `80` для клієнтського шлюзу, `30300` для Grafana).
  * Внутрішні міжсервісні маршрути (`/internal/*`) доступні виключно всередині кластерної мережі (`ClusterIP`) і примусово блокуються (`403 Forbidden`) на зовнішньому шлюзі.
* **Керування кластером без `sudo`:** налаштовано копіювання конфігурації `/etc/rancher/k3s/k3s.yaml` у `~/.kube/config` користувача `azureuser` для зручної роботи з `kubectl`.

---

## 5. Автоматизація верифікації та бенчмаркінгу (`load-tests/`)

Для підтвердження працездатності після кожного оновлення та збору об'єктивних метрик продуктивності створено набір скриптів у директорії `load-tests/`:
1. **`smoke-test.sh`** — автоматизована перевірка після деплою (health-чеки, блокування `/internal/*`, JWT-авторизація, переказ із `Idempotency-Key`, доставка подій через RabbitMQ).
2. **`benchmark.js`** — навантажувальний тест на базі **k6** із профілем `hpa` (до 60 VU) для верифікації спрацювання HPA та візуалізації піків у Grafana.
3. **`identical-workload.js` та `run-identical-suite.sh`** — відтворюваний пайплайн порівняльного тестування (відкрита модель `constant-arrival-rate` на $20\text{ запитів/с}$), який почергово розгортає Lab 3 Monolith, Lab 3 Microservices та Lab 4 K3s на одній VM, експортує JSON-звіти та формує зведену таблицю `load-tests/results/comparison.md`.