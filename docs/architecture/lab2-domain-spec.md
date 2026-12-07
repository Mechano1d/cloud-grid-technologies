# Lab 2 Architecture & Domain Specification — Extended Online Banking System

- **Status:** Accepted for Lab 2 (`feat/backend-lab2-containers-and-events`)
- **Related:** [001-backend-architecture.md](001-backend-architecture.md), [lab1-monolith.yaml](../openapi/lab1-monolith.yaml), [lab2-monolith.yaml](../openapi/lab2-monolith.yaml)

## 1. Objectives & Architectural Drivers

Lab 2 transforms the Lab 1 modular monolith into a multi-container, event-driven system while deepening domain logic and database modeling so every future microservice in Lab 3 (`client-service`, `account-service`, `transaction-service`, `notification-service`) owns a non-trivial, self-contained schema (3–4 tables per bounded context, 15 tables total, zero cross-schema foreign keys).

Key architectural drivers incorporated from team architecture review and course lectures:
1. **Mitigating `Chatty Services`:** `Clients` publishes `ClientRegistered`, `ClientStatusChanged`, and `ClientKycReviewed` events so `Notifications` maintains a local read-only projection (`notifications.client_notification_preferences`) without synchronous REST calls during event processing.
2. **Mitigating `Data Pump`:** `Transactions` exposes SQL-computed account aggregates (`GET /api/v1/accounts/{accountId}/aggregates?periodMonths=12`) ready for client analytics, Lab 3 benchmarks, and Course Project `scoring-service`.
3. **Effective Exactly-Once Event Delivery:** Producer writes events into `transactions.outbox_messages` inside the same PostgreSQL transaction (**Transactional Outbox — Polling Publisher**); consumer (`NotificationWorker`) deduplicates via unique `(event_id, client_id, channel)` (**Idempotent Consumer**) and manually acknowledges messages only after database commit, routing unrecoverable failures to a Dead Letter Exchange/Queue.
4. **Defense-in-Depth Containers:** 6 linked containers (`gateway`, `frontend`, `app`, `notification-worker`, `postgres`, `rabbitmq`) isolated across 3 Docker networks (`edge_net`, `app_net`, `data_net`) with non-root .NET images, multi-stage builds, health checks, and externalized `.env` configuration.

---

## 2. User Stories

### Module 1: `Clients` (`client-service` boundary)
- **US-C1 (KYC Submission):** As an authenticated client, I want to submit identity verification details (document type and number) so my KYC status moves from `Unverified` to `Pending` and I can unlock higher transfer limits after approval.
- **US-C2 (KYC Review):** As an administrator, I want to view pending KYC applications and approve or reject them with a review note so compliance verification is enforced and `client.kyc_reviewed` is published.
- **US-C3 (Session & Refresh Token Management):** As a client, I want to refresh my short-lived JWT using a rotating refresh token, list active sessions, and revoke a session or all sessions; blocking a client automatically revokes all active sessions.
- **US-C4 (Client Status Audit):** As an administrator, I want every client status change (`Active` ↔ `Blocked`) recorded in an immutable audit trail (`client_status_history`) and published as `client.status_changed`.

### Module 2: `Accounts` (`account-service` boundary)
- **US-A1 (Account Limits Management):** As a client, I want to view and configure single-transfer and daily-transfer limits on my accounts within bank ceilings determined by my KYC status (`Unverified`: 50,000 / 150,000; `Verified`: 500,000 / 1,500,000).
- **US-A2 (Funds Hold Lifecycle):** As an administrator or payment workflow, I want to place a hold (`Active`) reserving part of an account balance (`available_balance = balance - blocked_amount`), then `Capture` or `Release` it atomically.
- **US-A3 (Account Freeze / Unfreeze):** As a client (owner) or administrator, I want to freeze/unfreeze an account with a reason so transfers and holds are blocked without closing the account (`account.status_changed`).
- **US-A4 (Immutable Balance Ledger):** As a client or auditor, I want to inspect a chronological balance ledger (`InitialDeposit`, `Debit`, `Credit`, `HoldCapture`, `Fee`) with `balance_after` snapshots for every monetary change.

### Module 3: `Transactions` (`transaction-service` boundary)
- **US-T1 (Categorized & Limit-Checked Transfers with Outbox):** As a client, I want transfers to check single/daily account limits, auto-classify or accept a spending category, apply transparent tiered fees (`0` for own-account transfers or amounts ≤ `10,000.00`; `0.5%` capped at `100.00` for third-party transfers > `10,000.00`), and persist `payment.completed` / `payment.failed` atomically in the Outbox.
- **US-T2 (Payment Templates):** As a client, I want to save frequent recipient details (name, IBAN, default amount, category, description) and execute transfers from a saved template.
- **US-T3 (Account Financial Aggregates):** As a client, I want SQL-aggregated income, expenses, fees, average monthly turnover, transfer counts, and per-category breakdown over `1..24` months via `GET /api/v1/accounts/{accountId}/aggregates`.

### Module 4: `Notifications` (`notification-worker` / `notification-service` boundary)
- **US-N1 (Template-Rendered Async Notifications):** As a client, I want automatic notifications for completed/failed transfers (both sender and recipient), client status/KYC updates, and account freeze/hold events rendered from templates with idempotent delivery.
- **US-N2 (Notification Channel Preferences):** As a client, I want to configure enabled channels (`Email`, `Sms`, `Push`, `InApp`) and minimum transaction amount threshold.
- **US-N3 (In-App Notification Inbox):** As a client, I want to list my notifications and mark them as read (`GET /api/v1/notifications`, `PATCH /api/v1/notifications/{id}/read`).

---

## 3. Database Schema (4 Isolated Schemas, 15 Tables, Zero Cross-Schema FKs)

```mermaid
erDiagram
    CLIENTS ||--o{ CLIENT_KYC_DOCUMENTS : submits
    CLIENTS ||--o{ CLIENT_STATUS_HISTORY : tracks
    CLIENTS ||--o{ CLIENT_SESSIONS : holds

    ACCOUNTS ||--o{ ACCOUNT_HOLDS : reserves
    ACCOUNTS ||--|| ACCOUNT_LIMITS : enforces
    ACCOUNTS ||--o{ BALANCE_ENTRIES : records

    TRANSACTION_CATEGORIES ||--o{ TRANSACTIONS : classifies
    TRANSACTION_CATEGORIES ||--o{ PAYMENT_TEMPLATES : tags
    TRANSACTIONS ||--o{ OUTBOX_MESSAGES : emits

    NOTIFICATION_TEMPLATES ||--o{ NOTIFICATION_LOGS : renders
    CLIENT_NOTIFICATION_PREFERENCES ||--o{ NOTIFICATION_LOGS : configures
```

| Schema | Tables | Notes & Invariants |
|---|---|---|
| `clients` | `clients`, `client_kyc_documents`, `client_status_history`, `client_sessions` | `clients` adds `kyc_status` and `updated_at_utc`. Refresh tokens are stored exclusively as SHA-256 hashes (`refresh_token_hash`). |
| `accounts` | `accounts`, `account_holds`, `account_limits`, `balance_entries` | `accounts` adds `account_type`, `frozen_reason`, `closed_at_utc`. Row-level locking (`SELECT ... FOR UPDATE ORDER BY id`) protects all balance and hold mutations. `balance >= 0`, `blocked_amount >= 0`, `blocked_amount <= balance`. |
| `transactions` | `transactions`, `transaction_categories`, `payment_templates`, `outbox_messages` | `transactions` adds `category_id` (nullable FK to `transaction_categories`) and `fee_amount >= 0`. `outbox_messages` uses sequential `bigint` identity `id` with partial index `WHERE processed_at_utc IS NULL`. |
| `notifications` | `notification_templates`, `client_notification_preferences`, `notification_logs` | Unique index `ux_notification_logs_idempotency` on `(event_id, client_id, channel)` enforces idempotent consumption. |

---

## 4. RabbitMQ Topology & Event Contracts

- **Primary Exchange:** `onlinebanking.events` (`type: topic`, `durable: true`)
- **Dead Letter Exchange:** `onlinebanking.events.dlx` (`type: topic`, `durable: true`)
- **Worker Queue:** `notifications.events` (`durable: true`, `x-dead-letter-exchange: onlinebanking.events.dlx`, `x-dead-letter-routing-key: notifications.dlq`)
- **Dead Letter Queue:** `notifications.dlq` (`durable: true`, bound to `onlinebanking.events.dlx` with `notifications.dlq`)
- **Bindings on `notifications.events`:** `payment.#`, `client.#`, `account.#`

### Published Events

| EventType | Routing Key | Producer Module | Payload Fields |
|---|---|---|---|
| `PaymentCompleted` | `payment.completed` | `Transactions` | `eventId`, `occurredAtUtc`, `correlationId`, `transactionId`, `fromAccountId`, `toAccountId`, `fromClientId`, `toClientId`, `toIban`, `amount`, `feeAmount`, `currency`, `description` |
| `PaymentFailed` | `payment.failed` | `Transactions` | `eventId`, `occurredAtUtc`, `correlationId`, `transactionId`, `fromAccountId`, `toAccountId`, `fromClientId`, `toIban`, `amount`, `currency`, `failureCode`, `failureReason` |
| `ClientRegistered` | `client.registered` | `Clients` | `eventId`, `occurredAtUtc`, `correlationId`, `clientId`, `fullName`, `email`, `phone`, `status`, `kycStatus` |
| `ClientStatusChanged` | `client.status_changed` | `Clients` | `eventId`, `occurredAtUtc`, `correlationId`, `clientId`, `previousStatus`, `newStatus`, `reason`, `changedByClientId` |
| `ClientKycReviewed` | `client.kyc_reviewed` | `Clients` | `eventId`, `occurredAtUtc`, `correlationId`, `clientId`, `documentId`, `kycStatus`, `reviewNote` |
| `AccountStatusChanged` | `account.status_changed` | `Accounts` | `eventId`, `occurredAtUtc`, `correlationId`, `accountId`, `clientId`, `iban`, `previousStatus`, `newStatus`, `reason` |
| `AccountHoldChanged` | `account.hold_changed` | `Accounts` | `eventId`, `occurredAtUtc`, `correlationId`, `holdId`, `accountId`, `clientId`, `action`, `amount`, `currency`, `reason` |

---

## 5. Multi-Container Topology & Network Segmentation

| Container | Image / Build | Exposed Port | Networks | Purpose |
|---|---|---|---|---|
| `gateway` | `gateway/Dockerfile` (`nginx:1.29-alpine`) | Host `${GATEWAY_PORT:-8080}:80` | `edge_net`, `app_net` | Single public ingress; routes `/api/`, `/health`, `/openapi/`, `/scalar/` to `app`, `/worker-health` to `notification-worker`, and `/` to `frontend`. Propagates `X-Correlation-Id`. |
| `frontend` | `frontend/Dockerfile` | Internal `80` | `edge_net` | React 19 SPA static bundle served via nginx. |
| `app` | `infra/Dockerfile` (`.NET 10`) | Internal `8080` | `app_net`, `data_net` | Modular Monolith REST API + Outbox Polling Publisher. |
| `notification-worker` | `infra/Dockerfile.worker` (`.NET 10`) | Internal `8081` | `app_net`, `data_net` | Stateless RabbitMQ consumer (`NotificationWorker`) + `/health`. |
| `postgres` | `postgres:17-alpine` | Internal `5432` | `data_net` | Persistent PostgreSQL (`postgres_data` named volume). |
| `rabbitmq` | `rabbitmq:4-management-alpine` | Internal `5672`, `15672` | `data_net` | Durable AMQP broker (`rabbitmq_data` named volume). |
