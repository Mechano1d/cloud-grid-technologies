# Lab 3 Architecture: Monolith vs Microservices Comparison & Benchmark Readiness

- **Branch:** `feat/backend-lab3-microservices`
- **Related:** [lab2-domain-spec.md](lab2-domain-spec.md), [lab3-microservices.yaml](../openapi/lab3-microservices.yaml), [docker-compose.microservices.yml](../../docker-compose.microservices.yml)

---

## 1. Microservices Topology & Boundaries

All 35 public routes (`/api/v1/*`) remain identical to the Lab 2 Modular Monolith behind the `nginx` API Gateway (`gateway/nginx.microservices.conf`), allowing the React frontend, functional integration tests, and k6/Locust load scripts to run unmodified against both architectures.

```mermaid
flowchart TB
    CLIENT["Web Client / Load Runner (k6, Locust)"] --> GW["nginx API Gateway (:8080)<br/>Blocks /internal/* (403)<br/>Dynamic DNS (127.0.0.11)"]

    GW -->|"/"| FE["frontend (React 19 SPA)"]
    GW -->|"/api/v1/auth<br/>/api/v1/clients"| CLI["client-service<br/>(0.35 CPU / 224M)"]
    GW -->|"/api/v1/accounts<br/>(excl. aggregates)"| ACC["account-service<br/>(0.45 CPU / 224M)"]
    GW -->|"/api/v1/transactions<br/>/api/v1/accounts/*/aggregates"| TRX["transaction-service<br/>(0.45 CPU / 224M, scalable)"]
    GW -->|"/api/v1/notifications"| NOT["notification-service<br/>(0.25 CPU / 224M)"]

    TRX ==>|"POST /internal/accounts/transfer<br/>GET /internal/accounts/*<br/>(REST + Polly Resilience + X-Internal-Api-Key)"| ACC
    TRX -->|"GET /internal/clients/*/status"| CLI
    ACC -->|"GET /internal/clients/*/status"| CLI
    NOT -->|"GET /internal/clients/*/status"| CLI

    CLI --- CLIDB[("postgres-clients<br/>clients schema<br/>0.25 CPU / 128M")]
    ACC --- ACCDB[("postgres-accounts<br/>accounts schema + processed_transfers<br/>0.25 CPU / 128M")]
    TRX --- TRXDB[("postgres-transactions<br/>transactions schema<br/>0.25 CPU / 128M")]
    NOT --- NOTDB[("postgres-notifications<br/>notifications schema<br/>0.25 CPU / 128M")]

    CLI -.->|"Outbox -> RabbitMQ"| RMQ[["rabbitmq<br/>onlinebanking.events (+ DLX/DLQ)<br/>1.0 CPU / 512M"]]
    ACC -.->|"Outbox -> RabbitMQ"| RMQ
    TRX -.->|"Outbox -> RabbitMQ"| RMQ
    RMQ -.->|"notifications.events<br/>(Idempotent Consumer)"| NOT
```

### Key Distributed Design Guarantees
1. **Strict Database-per-Service:** Each microservice owns a dedicated PostgreSQL 17 instance (`postgres-clients`, `postgres-accounts`, `postgres-transactions`, `postgres-notifications`) with independent EF Core migration histories and zero cross-service foreign keys.
2. **Exclusive Balance Ownership & Idempotent Transfers:** Only `AccountService` modifies balances via `SELECT ... FROM accounts.accounts WHERE id IN (...) ORDER BY id FOR UPDATE`. Duplicate retries on `POST /internal/accounts/transfer` are deduplicated inside the same database transaction via `accounts.processed_transfers` keyed by `transaction_id`.
3. **Closed Local DB Transaction During HTTP Calls:** `TransactionService` (`DistributedTransferExecutionCoordinator`) persists `Pending`, closes the DB transaction before calling `AccountService` over HTTP (preventing Npgsql pool starvation under load), and runs `GET /internal/accounts/transfers/{transactionId}` reconciliation on ambiguous timeouts — committing `Completed` if confirmed, or keeping `Pending` (`ErrorType.Unavailable` -> `503`) for background `PendingTransferReconciliationService` / idempotent retry recovery without falsely emitting `PaymentFailedEvent`.
4. **Resilience & Security (`OnlineBanking.ServiceChassis`):** Typed internal clients use `Microsoft.Extensions.Http.Resilience` (3s attempt timeout, 10s total timeout, 2 exponential retries with jitter, circuit breaker), `X-Correlation-Id` propagation, `X-Internal-Api-Key` fixed-time verification on `/internal/*`, and case-insensitive Gateway blocking (`location ~* ^/internal(/|$) { return 403; }`).

---

## 2. Resource Parity (Monolith vs Microservices)

To ensure fair apples-to-apples benchmarking between `docker-compose.yml` and `docker-compose.microservices.yml`, total CPU and memory limits are matched identically:

| Layer | Monolith Stack (`docker-compose.yml`) | Microservices Stack (`docker-compose.microservices.yml`) | Parity Check |
|---|---|---|---|
| **Backend .NET Runtime** | `app` (`1.00 CPU / 512M`) + `notification-worker` (`0.50 CPU / 384M`) = **`1.50 CPU / 896M`** | `client-service` (`0.35 / 224M`) + `account-service` (`0.45 / 224M`) + `transaction-service` (`0.45 / 224M`) + `notification-service` (`0.25 / 224M`) = **`1.50 CPU / 896M`** | **Exact match** |
| **PostgreSQL** | `postgres` = **`1.00 CPU / 512M`** | `postgres-clients` + `postgres-accounts` + `postgres-transactions` + `postgres-notifications` (`4 × 0.25 CPU / 128M`) = **`1.00 CPU / 512M`** | **Exact match** |
| **Message Broker** | `rabbitmq` = **`1.00 CPU / 512M`** | `rabbitmq` = **`1.00 CPU / 512M`** | **Exact match** |
| **Gateway & Frontend** | `gateway` (`0.50 / 128M`) + `frontend` (`0.50 / 128M`) = **`1.00 CPU / 256M`** | `gateway` (`0.50 / 128M`) + `frontend` (`0.50 / 128M`) = **`1.00 CPU / 256M`** | **Exact match** |
| **Total Stack Budget** | **`4.50 CPU / 2176M RAM`** (6 containers) | **`4.50 CPU / 2176M RAM`** (11 containers) | **Exact match** |

---

## 3. Reproducible Run, Scaling & Smoke-Test Commands

### Run Monolith Stack (Lab 2 baseline)
```bash
cp .env.example .env
docker compose up --build
```

### Run Microservices Stack (Lab 3 baseline)
```bash
cp .env.example .env
docker compose -f docker-compose.microservices.yml up --build
```

### Horizontal Scaling Test (scale only hot transfer path)
```bash
docker compose -f docker-compose.microservices.yml up --build --scale transaction-service=3
```

### Smoke-Test Gateway, `/internal/*` Protection & Service Health
```bash
# Public Gateway health (`GET /health` probes client-service; query all four `/health/{service}` endpoints for full-stack readiness)
curl -fsS http://localhost:8080/health
curl -fsS http://localhost:8080/health/clients
curl -fsS http://localhost:8080/health/accounts
curl -fsS http://localhost:8080/health/transactions
curl -fsS http://localhost:8080/health/notifications

# Verify internal routes are blocked externally at the Gateway (expect HTTP 403)
curl -i http://localhost:8080/internal/accounts/transfers/00000000-0000-0000-0000-000000000000
```

### Local Debug Ports (1 replica per service)
```bash
docker compose -f docker-compose.microservices.yml -f docker-compose.microservices.debug.yml up --build
```

---

## 4. Benchmark Measurement Templates (For R2 / R3 Execution)

> Note: No synthetic or estimated metrics are recorded here. Execute identical k6/Locust scenarios against both Compose stacks (and cloud deployments) and fill in observed measurements only.

### 4.1 Throughput, Latency & Error Rate Comparison

| Scenario | Metric | Monolith (1x `app`) | Microservices (1x each) | Microservices (`transaction-service=3`) |
|---|---|---|---|---|
| **Auth / Profile Read (`GET /api/v1/clients/me`)** | RPS | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| **Auth / Profile Read** | p50 / p95 latency (ms) | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| **Auth / Profile Read** | Error rate (%) | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| **Accounts Read (`GET /api/v1/accounts`)** | RPS | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| **Accounts Read** | p50 / p95 latency (ms) | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| **Transfer Write (`POST /api/v1/transactions/transfers`)** | RPS | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| **Transfer Write** | p50 / p95 latency (ms) | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| **Transfer Write** | Error rate (%) | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| **Aggregates Read (`GET /api/v1/accounts/{id}/aggregates`)** | RPS / p95 (ms) | *Pending measurement* | *Pending measurement* | *Pending measurement* |

### 4.2 Scaling & Resource Utilization Observations

| Architecture | Scaling Configuration | Peak Sustainable RPS | Avg CPU % | Peak RAM (MiB) | Bottleneck Observed |
|---|---|---|---|---|---|
| Monolith | 1x `app` (1.0 CPU / 512M) | *Pending measurement* | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| Monolith | 2x `app` (scaled behind nginx) | *Pending measurement* | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| Microservices | 1x per service | *Pending measurement* | *Pending measurement* | *Pending measurement* | *Pending measurement* |
| Microservices | `--scale transaction-service=3` | *Pending measurement* | *Pending measurement* | *Pending measurement* | *Pending measurement* |

---

## 5. Development & Operations Experience (DevEx / OpsEx) Analysis

Concrete differences observed directly while decomposing `OnlineBanking.slnx`:

| Dimension | Modular Monolith (`backend/src/Monolith/`) | Microservices (`backend/src/Services/`) | Practical Trade-off |
|---|---|---|---|
| **Codebase & Projects** | 7 backend projects (`Shared`, `Infrastructure`, `Persistence`, 4 modules, `Api`) + `NotificationWorker`. | Adds `OnlineBanking.ServiceChassis` + 4 host projects (`ClientService`, `AccountService`, `TransactionService`, `NotificationService`) reusing the same 4 domain modules. | Domain logic stayed untouched behind `OnlineBanking.Shared` contracts; boilerplate shifted to 4 `DbContext`s, 4 repository sets, and HTTP adapters (`HttpClientsApi`, `HttpAccountsApi`). |
| **Module Boundaries** | **Soft boundaries** inside one CLR process (enforced via `ModuleBoundaryTests`). | **Hard boundaries** across separate processes, networks (`app_net`), and `X-Internal-Api-Key` (`MicroserviceBoundaryTests`). | Impossible to accidentally join across schemas or leak `ChangeTracker` state across services, at the cost of network serialization and DTO mapping. |
| **Data & Migrations** | Single `OnlineBankingDbContext` and 1 EF Core migration stream (`OnlineBanking.Persistence/Migrations`). | 4 independent `DbContext`s, 4 migration streams, and 4 exported SQL scripts (`docs/database/lab3-*-migrations.sql`). | Independent schema evolution and database isolation, but local setup and migration verification require 4x the database targets. |
| **Transaction Consistency** | Single PostgreSQL ACID transaction (`InProcessTransferExecutionCoordinator`) covering `transactions`, `accounts`, and `outbox_messages`. | Closed local DB tx around HTTP (`DistributedTransferExecutionCoordinator`), `accounts.processed_transfers` idempotency, Polly retry/circuit breaker, and `GetExecutedTransferAsync` reconciliation. | Eliminates distributed locks/2PC while staying safe against double-debit and `Pending`-stuck rows, at the cost of explicit reconciliation & `503` handling code. |
| **Build, Deploy & Debugging** | 2 backend Dockerfiles (`Dockerfile`, `Dockerfile.worker`), 6 containers total, single log stream for API requests. | 4 backend Dockerfiles + dedicated Gateway Dockerfile (`11` containers total); cross-service debugging requires correlating `X-Correlation-Id` across nginx -> `TransactionService` -> `AccountService`/`ClientService` -> RabbitMQ -> `NotificationService`. | Significantly higher Docker/Compose surface area (`docker-compose.microservices.yml`), mitigated via `OnlineBanking.ServiceChassis` and structured `CorrelationId` scopes. |
| **Scaling Granularity** | Scaling transfers scales all modules together (`Clients`, `Accounts`, `Notifications` endpoints). | Scaling `transaction-service` (`--scale transaction-service=3`) targets only transfer orchestration and SQL aggregates. | Under fixed total RAM (`896M`), splitting into 4 .NET processes reduces per-service memory headroom (`224M` each vs `512M` for monolith `app`), making real load tests essential to evaluate net throughput vs network-hop overhead. |
