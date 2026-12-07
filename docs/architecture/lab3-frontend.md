# R2 Report — Frontend for Lab 3

**Course:** Cloud and GRID Technologies  
**Topic:** Online Banking System — client for the monolith and microservices  
**Role:** R2 — Frontend / QA / Load  
**Milestone:** Lab 3 — Monolith vs Microservices

## 1. Goal and outcome

The frontend uses a shared public contract for the Lab 2 modular monolith and
Lab 3 microservices. Switching between topologies requires no separate screens,
service URLs, or knowledge of database boundaries: the browser communicates
with the API Gateway. This work aligns with the
[Lab 3 architecture comparison](lab3-microservices-comparison.md) and the
[microservices contract](../openapi/lab3-microservices.yaml).

The frontend uses the standard public routes for authentication/clients,
accounts, transactions, aggregates, and notifications. It also provides an
overview of available service health-check routes through the gateway. The SPA
remains topology-agnostic and does not connect directly to databases, internal
services, or use `X-Internal-Api-Key`.

The frontend changes do not modify `backend/`, the gateway, or Compose, and no
load comparison was run. No RPS, latency, or resource figures were fabricated;
they should be measured using separate k6/Locust scenarios based on the
[benchmark template](lab3-microservices-comparison.md).

## 2. API and scaling

```mermaid
flowchart LR
    Browser["React SPA<br/>same client"] --> Gateway["nginx API Gateway"]
    Gateway --> Monolith["Lab 2: modular monolith"]
    Gateway --> Services["Lab 3: client / account / transaction / notification"]
    Services --> Databases["Isolated service databases"]
```

Scaling `transaction-service` requires no frontend changes: requests continue
to go through the gateway, and each write attempt receives a new
`Idempotency-Key`. Users can select an aggregate period of 1–24 months; service
invocation details remain the server's responsibility.

The API contract does not provide an operation to revoke another refresh
session by ID. The client supports ending the current session and logout-all,
and clearly explains this limitation instead of calling an undocumented
endpoint.

## 3. Instructions and related documents

- Running the monolith and microservices: [frontend/README.md](../../frontend/README.md).
- Architecture comparison and benchmark template:
  [lab3-microservices-comparison.md](lab3-microservices-comparison.md).
- API contract: [lab3-microservices.yaml](../openapi/lab3-microservices.yaml).
- AI usage disclosure: [R2 AI log](../ai-logs/r2-frontend/lab3-frontend.md).
