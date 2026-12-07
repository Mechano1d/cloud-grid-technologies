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

## 4. Benchmark Results (Measured)

All measurements were taken with **k6** on the same Azure VM (`vm-banking-app`), running one architecture at a time with the resource budgets from section 2. Raw k6 summaries: [`load-tests/results/example/`](../../load-tests/results/example/). Analysis in Ukrainian: [Lab 3 report](../reports/lab3.md).

### 4.1 Closed model — fixed concurrency (`benchmark.js`, `PROFILE=compare`)

25 looping VUs for 60 s, 2 seeded users (`alice`, `bob`); mix: 40% aggregates read, 35% transfers, 25% notifications read.

| Metric | Monolith (1x `app`) | Microservices (1x each) |
|---|---:|---:|
| Total requests | 5274 | 3855 |
| Throughput | **87.3 req/s** | **63.8 req/s** |
| Avg / median latency | 137.7 ms / 37.2 ms | 226.3 ms / 150.3 ms |
| p95 latency (all requests) | 664.2 ms | 623.2 ms |
| p95 read (aggregates + notifications) | 74.8 ms | 278.4 ms |
| p95 transfer | 1030 ms | 852.1 ms |
| Error rate | 0.00% | 0.00% |

Screenshots: [`monolith_load_test.png`](../reports/img/lab3/monolith_load_test.png), [`mocriservices_load_test.png`](../reports/img/lab3/mocriservices_load_test.png).

> Transfer p95 is lower for microservices only in this scenario: all transfers hit the same two accounts, so the monolith's higher concurrency produces more row-lock contention. The open-model test below uses 16 isolated users and does not show this effect.

### 4.2 Open model — fixed arrival rate (`identical-workload.js`, `run-identical-suite.sh`)

`constant-arrival-rate` of 20 business iterations/s for 60 s (1200 planned), pool of 16 isolated users, every 5th transfer replayed with the same `Idempotency-Key`.

| Architecture | Iterations completed | Achieved RPS | Avg | p50 | p95 | Transfer p95 | Replay p95 | Workflow errors |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| Monolith (Compose) | 1201 / 1200 (100%) | 63.5 req/s | 18.9 ms | 10.2 ms | 43.1 ms | 71.2 ms | 19.3 ms | 0.00% |
| Microservices (Compose) | 1105 / 1200 (92%) | 57.5 req/s | 235.8 ms | 74.4 ms | 1028.3 ms | 1386.1 ms | 935.5 ms | 0.00% |
| Microservices (k3s, Lab 4) | 932 / 1200 (78%) | 46.6 req/s | 1330.4 ms | 1063.8 ms | 3643.4 ms | 4186.6 ms | 2525.4 ms | 0.00% |

### 4.3 Not measured yet

- Per-endpoint breakdown (`GET /api/v1/clients/me`, `GET /api/v1/accounts`) — the scenarios above report combined read latency.
- Monolith with 2x `app` and microservices with `--scale transaction-service=3` in Compose. Horizontal scaling was verified in Lab 4 via Kubernetes HPA (1 → 4 replicas of `transaction-service`), see [Lab 4 report](../reports/lab4.md).
- Per-container CPU/RAM under load in Compose. Cluster-level CPU/RAM under load is captured in Grafana for Lab 4.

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
