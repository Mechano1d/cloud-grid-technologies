# R2 Report — Frontend for Lab 2

**Course:** Cloud and GRID Technologies  
**Topic:** Online Banking System — frontend support for the Lab 2 domain model  
**Role:** R2 — Frontend / QA / Load  
**Milestone:** Lab 2 — Containerized App

## 1. Goal and outcome

The React/TypeScript client was extended to use the domain capabilities
described in the [Lab 2 specification](lab2-domain-spec.md) through the
existing HTTP API. The frontend does not replace server-side domain rules:
ownership, role, KYC, limit, balance, fee, and transaction checks remain the
backend's responsibility. No changes were made to `backend/`.

The client now supports:

- submitting KYC documents, checking their status, and viewing sessions;
- opening Checking/Savings accounts, changing limits, freezing accounts, and
  viewing holds and the immutable ledger; administrators can create, capture,
  and release holds;
- making categorized transfers, managing payment templates, and viewing
  income, expense, fee, and category aggregates;
- viewing the inbox, marking notifications as read, and changing delivery
  channel preferences.

## 2. Architecture and responsibilities

```mermaid
flowchart LR
    Browser["React SPA"] -->|"REST + Bearer JWT<br/>X-Correlation-Id"| Gateway["API Gateway"]
    Gateway --> Monolith["Lab 2 modular monolith"]
    Monolith --> Events["Outbox → RabbitMQ → NotificationWorker"]
    Browser -. "public health checks only" .-> Gateway
```

The frontend uses the [Lab 2 OpenAPI contract](../openapi/lab2-monolith.yaml).
In the Docker stack, the root Compose configuration sets
`VITE_API_BASE_URL=/`, so the browser uses the same origin as the gateway. A
separate Docker deployment for the frontend is unnecessary: the existing
Compose files already build the SPA, gateway, and services together.

The UI cannot revoke an arbitrary session by `sessionId`: the OpenAPI contract
provides a session list, logout using the current browser's refresh token, and
logout-all, but it does not expose other sessions' refresh tokens or an
endpoint to revoke a session by ID. The interface explains this limitation
instead of simulating an unsupported action.

## 3. Instructions and related documents

- Developer and user instructions: [frontend/README.md](../../frontend/README.md).
- Domain requirements: [lab2-domain-spec.md](lab2-domain-spec.md).
- API contract: [lab2-monolith.yaml](../openapi/lab2-monolith.yaml).
- AI usage disclosure: [R2 AI log](../ai-logs/r2-frontend/lab2-frontend.md).
