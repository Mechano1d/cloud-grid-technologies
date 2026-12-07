# Online Banking System — Cloud & GRID Technologies

Unified team monorepo for the **Cloud and GRID Technologies** course (KPI, Group ІТ-51мн).
The project evolves a single **Online Banking System** across all 4 laboratory works and the final course project.

## Domain & Milestones

Core domain: **Clients + Accounts + Transfers**, extended with **Notifications**, **Credits**, **Credit Scoring**, and **Audit**.

| Tag | Milestone | Architecture Scope |
|---|---|---|
| `lab1` | Lab 1 — Cloud Application | `.NET 10` Monolith (Clients, Accounts, Transfers, JWT, PostgreSQL) + Web UI + Cloud deploy |
| `lab2` | Lab 2 — Containerized App | Multi-container Docker Compose (`gateway`, `app`, `postgres`, `rabbitmq`, `notification-worker`, `frontend`) |
| `lab3` | Lab 3 — Monolith vs Microservices | Microservices (`client`, `account`, `transaction`, `notification` services) benchmarked against Monolith |
| `lab4` | Lab 4 — Cloud Resource Management | Kubernetes + HPA, Prometheus + Grafana, GitHub Actions CI/CD, Terraform |
| `project` | Course Project | Full system + `credit-service`, `scoring-service`, `audit-service`, canary release & presentation |

## Team Roles

| Role | Scope | Key Directories |
|---|---|---|
| **R1 — Backend / Domain** | `.NET 10` API, domain logic, JWT auth, PostgreSQL migrations, monolith -> microservices | `backend/` |
| **R2 — Frontend / QA / Load** | Web client, API integration tests, k6/Locust benchmarks | `frontend/`, `load-tests/` |
| **R3 — DevOps / Cloud** | Cloud DB & hosting, Dockerfiles, Compose, K8s/HPA, Terraform, CI/CD | `infra/`, `.github/workflows/` |
| **R4 — Integration / Observability / PM** | RabbitMQ, API Gateway, Prometheus/Grafana, OpenAPI, reports & presentation | `gateway/`, `infra/monitoring/`, `docs/` |

## Repository Structure

```text
.
├── .github/                              # CI/CD workflows and PR template
├── backend/                              # R1: .NET 10 backend ecosystem
│   ├── OnlineBanking.slnx                # Solution file
│   ├── Directory.Build.props             # Shared compiler & analyzer settings
│   ├── Directory.Packages.props          # Centralized NuGet versions
│   ├── src/
│   │   ├── Shared/OnlineBanking.Shared/  # Pure cross-module contracts, Result, Time
│   │   ├── Monolith/                     # Lab 1–3 Modular Monolith
│   │   │   ├── OnlineBanking.Api/
│   │   │   ├── OnlineBanking.Infrastructure/
│   │   │   ├── OnlineBanking.Persistence/
│   │   │   ├── OnlineBanking.Module.Clients/
│   │   │   ├── OnlineBanking.Module.Accounts/
│   │   │   ├── OnlineBanking.Module.Transactions/
│   │   │   └── OnlineBanking.Module.Notifications/
│   │   └── Services/                     # Lab 2+ workers & Lab 3+ microservices
│   │       ├── OnlineBanking.ServiceChassis/ # Shared internal auth, HTTP resilience, Outbox & hosting defaults
│   │       ├── ClientService/            # Clients, JWT/refresh sessions, KYC, status audit + Outbox
│   │       ├── AccountService/           # Accounts, IBAN, balances, holds, limits, ledger, idempotent transfer + Outbox
│   │       ├── TransactionService/       # Distributed transfer orchestration, categories, templates, aggregates + Outbox
│   │       ├── NotificationService/      # REST inbox/preferences API + idempotent RabbitMQ DLQ consumer
│   │       └── NotificationWorker/       # Lab 2 Monolith stack RabbitMQ consumer
│   └── tests/
│       ├── OnlineBanking.UnitTests/      # Domain, NetArchTest (monolith + microservices), orchestration & outbox tests
│       └── OnlineBanking.IntegrationTests/ # Testcontainers PostgreSQL + RabbitMQ (monolith + microservices E2E)
├── frontend/                             # R2: Web UI client
├── load-tests/                           # R2: k6 / Locust benchmark scripts & results
├── gateway/                              # R4: nginx reverse proxy / API Gateway (monolith + microservices)
├── infra/                                # R3 + R4: Dockerfiles, k8s, terraform, monitoring
├── docs/
│   ├── openapi/                          # Shared API contracts (lab1-monolith.yaml, lab2-monolith.yaml, lab3-microservices.yaml)
│   ├── architecture/                     # ADRs & specs (001-backend-architecture.md, lab2-domain-spec.md, lab3-microservices-comparison.md)
│   ├── database/                         # Idempotent PostgreSQL migration SQL scripts (Lab 1–3)
│   ├── reports/                          # Team lab reports
│   └── ai-logs/                          # Transparent AI usage logs per role
├── docker-compose.yml                    # Segmented 6-container Lab 2 Monolith stack
├── docker-compose.debug.yml              # Optional local debug port exposure override (Monolith)
├── docker-compose.microservices.yml      # Segmented 11-container Lab 3 Microservices stack (resource parity)
├── docker-compose.microservices.debug.yml # Optional local debug port exposure override (Microservices)
└── .env.example                          # Environment variable contract
```

## Quick Start (Lab 2 — Multi-Container Stack via Docker Compose)

Prerequisites: Docker Engine + Docker Compose v2.

1. Create a local environment file from `.env.example` (customize secrets before non-local use):

```bash
cp .env.example .env
```

2. Build and start all 6 linked containers (`gateway`, `frontend`, `app`, `notification-worker`, `postgres`, `rabbitmq`) across 3 segmented networks (`edge_net`, `app_net`, `data_net`):

```bash
docker compose up --build
```

3. Optional local debug ports (`postgres:5432`, RabbitMQ Management UI `http://localhost:15672`, direct API `8081`, worker `8082`):

```bash
docker compose -f docker-compose.yml -f docker-compose.debug.yml up --build
```

4. Verify gateway, API (PostgreSQL + RabbitMQ), and NotificationWorker health checks:

```bash
curl http://localhost:8080/health
curl http://localhost:8080/worker-health
```

5. Smoke-test end-to-end event flow (`POST /api/v1/transactions/transfers` -> `transactions.outbox_messages` -> RabbitMQ `onlinebanking.events` -> `NotificationWorker` -> `GET /api/v1/notifications` & `GET /api/v1/accounts/{accountId}/aggregates`):
   - Open `http://localhost:8080` in a browser (React SPA proxied by nginx gateway) or `http://localhost:8080/scalar/v1` (in `Development`).
   - Demo accounts seeded in `Development`: `alice@onlinebanking.local` / `Client#2026!`, `bob@onlinebanking.local` / `Client#2026!`, `admin@onlinebanking.local` / `Admin#2026!`.

- Lab 2 Domain, 15-Table DB & Event Spec: `docs/architecture/lab2-domain-spec.md`
- Lab 2 OpenAPI Contract: `docs/openapi/lab2-monolith.yaml`
- Lab 2 Idempotent SQL DDL: `docs/database/lab2-migrations.sql`

## Quick Start (Lab 3 — Microservices Stack & Monolith Comparison)

Both architectures expose identical `/api/v1/*` routes at `:8080` and enforce identical total CPU/RAM limits (`4.50 CPU / 2176M RAM`). Stop the Monolith stack before starting the Microservices stack (or override `MICROSERVICES_GATEWAY_PORT`).

1. Configure environment variables (`cp .env.example .env`) ensuring `JWT_SECRET_KEY` (>= 32 chars) and `INTERNAL_API_KEY` (>= 16 chars) are set.
2. Start the 11-container Microservices stack (`gateway`, `frontend`, 4 `.NET 10` microservices, 4 isolated `postgres` DBs, `rabbitmq`):

```bash
docker compose -f docker-compose.microservices.yml up --build
```

3. Scale `transaction-service` horizontally behind nginx dynamic DNS resolution:

```bash
docker compose -f docker-compose.microservices.yml up --build --scale transaction-service=3
```

4. Verify per-service health checks and confirm external access to `/internal/*` is blocked (`403`):

```bash
curl http://localhost:8080/health/clients
curl http://localhost:8080/health/accounts
curl http://localhost:8080/health/transactions
curl http://localhost:8080/health/notifications
curl -i http://localhost:8080/internal/clients/11111111-1111-1111-1111-111111111102/status
```

- Lab 3 Architecture, Resource Parity & DevEx/OpsEx Comparison: `docs/architecture/lab3-microservices-comparison.md`
- Lab 3 OpenAPI Contract: `docs/openapi/lab3-microservices.yaml`
- Lab 3 Idempotent SQL DDL: `docs/database/lab3-{clients,accounts,transactions,notifications}-migrations.sql`

## Quick Start (Backend — .NET 10 + PostgreSQL)

Prerequisites: [.NET 10 SDK](https://dotnet.microsoft.com/) and Docker (for local PostgreSQL and Testcontainers integration tests).

1. Start PostgreSQL and configure environment variables:

```bash
cp .env.example .env
docker run -d --name banking-postgres \
  -e POSTGRES_DB=online_banking \
  -e POSTGRES_USER=banking_user \
  -e POSTGRES_PASSWORD=change_me_local_password \
  -p 5432:5432 postgres:17-alpine
```

2. Export database and JWT environment variables (matching `.env`), then run the API (Development applies EF Core migrations and idempotent demo seed automatically):

```bash
export ConnectionStrings__Default="Host=localhost;Port=5432;Database=online_banking;Username=banking_user;Password=change_me_local_password"
export Jwt__SecretKey="replace_with_at_least_32_char_secret_key_for_local_dev"
dotnet run --project backend/src/Monolith/OnlineBanking.Api --environment Development --urls http://localhost:8080
```

3. Build and run all unit, architecture, and PostgreSQL integration tests:

```bash
dotnet build backend/OnlineBanking.slnx -c Release
dotnet test backend/OnlineBanking.slnx -c Release
```

- Interactive API docs (Scalar UI in `Development`): `http://localhost:8080/scalar/v1` (raw spec: `http://localhost:8080/openapi/v1.json`)
- Shared Lab 1 OpenAPI contract: `docs/openapi/lab1-monolith.yaml`
- Backend Architecture ADR: `docs/architecture/001-backend-architecture.md`
- Idempotent SQL DDL: `docs/database/initial-migrations.sql`

## Quick Start (Frontend — React + TypeScript)

Start the backend and PostgreSQL using the steps above. In a second terminal:

```powershell
cd frontend
npm ci
npm run dev
```

Open `http://localhost:5173`. To run the static UI in Docker instead, start the
backend first and run `docker compose -f frontend/docker-compose.yml up --build`
from the repository root. See [frontend/README.md](frontend/README.md) for
developer and user instructions, test commands, and API configuration.



## Cloud Deployment

The Lab 1 application is deployed on Render using separate
frontend, backend, and database services.

### Deployment Architecture

| Component | Technology | Hosting |
|---|---|---|
| Frontend | React 19, TypeScript, Vite | Render Static Site |
| Backend | ASP.NET Core 10 | Render Web Service (Docker) |
| Database | PostgreSQL | Render PostgreSQL |

The frontend communicates with the backend through HTTPS REST API
requests. The backend connects to PostgreSQL using an internal
database connection.

### Deployment URLs

| Component | URL |
|---|---|
| Frontend | [Production Frontend](https://online-banking-frontend-z7xx.onrender.com/) |
| Backend | [Production API](https://cloud-banking-app.onrender.com/) |
| API Documentation | [OpenAPI](https://cloud-banking-app.onrender.com/scalar/v1) |

### Deployment Documentation

- [Cloud Deployment Architecture](docs/architecture/003-cloud-deployment-architecture.md)

### Deployment Notes

- Backend is built and deployed using Docker.
- Frontend is built as a static Vite application.
- PostgreSQL is hosted separately from the application.
- Database migrations and optional seed initialization are
  controlled by backend startup configuration.
- Production credentials and JWT secrets are stored in
  Render environment variables and are not committed to Git.
