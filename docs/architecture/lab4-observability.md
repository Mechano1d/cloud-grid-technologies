# Lab 4 Architecture: Observability, Prometheus Metrics & Kubernetes Probes

- **Branch:** `feat/backend-lab4-observability`
- **Related:** [lab3-microservices-comparison.md](lab3-microservices-comparison.md), [lab3-microservices.yaml](../openapi/lab3-microservices.yaml), [ServiceWebDefaults.cs](../../backend/src/Services/OnlineBanking.ServiceChassis/Hosting/ServiceWebDefaults.cs)

---

## 1. Prometheus Scrape Targets (`GET /metrics`)

All .NET 10 hosts share a centralized OpenTelemetry configuration in `OnlineBanking.Infrastructure.Observability.ObservabilityExtensions` (`AddBankingObservability` / `MapBankingMetrics`).

External access to `/metrics` is blocked at both nginx gateways (`gateway/nginx.conf` and `gateway/nginx.microservices.conf`) via:

```nginx
location ~* ^/metrics(/|$) {
    return 403;
}
```

Prometheus must scrape services directly inside the private network (`app_net` in Docker Compose or cluster-internal Kubernetes Services).

| Service | Host / Service Name | Port | Metrics Path | `service.name` Resource |
|---|---|---|---|---|
| Client Service | `client-service` | `8080` | `/metrics` | `online-banking-client-service` |
| Account Service | `account-service` | `8080` | `/metrics` | `online-banking-account-service` |
| Transaction Service | `transaction-service` | `8080` | `/metrics` | `online-banking-transaction-service` |
| Notification Service | `notification-service` | `8080` | `/metrics` | `online-banking-notification-service` |
| Monolith API (comparison) | `app` | `8080` | `/metrics` | `online-banking-monolith` |
| Notification Worker (monolith) | `notification-worker` | `8081` | `/metrics` | `online-banking-notification-worker` |

---

## 2. Custom Business Metrics & PromQL Examples (R4)

Custom metrics are emitted by `BankingMetrics` under `System.Diagnostics.Metrics.Meter` `"OnlineBanking.Metrics"`, alongside ASP.NET Core (`OpenTelemetry.Instrumentation.AspNetCore`), outbound HTTP client (`OpenTelemetry.Instrumentation.Http`), and .NET CLR/GC (`OpenTelemetry.Instrumentation.Runtime`) metrics.

| Prometheus Metric Name | Type | Unit | Labels | Description |
|---|---|---|---|---|
| `banking_transfers_total` | Counter | — | `status` (`completed` \| `failed` \| `indeterminate`), `currency` | Total transfer attempts by execution outcome and ISO currency |
| `banking_transfer_duration_seconds` | Histogram | `s` | `status` (`completed` \| `failed` \| `indeterminate`), `currency` | Transfer execution latency distribution (`_bucket`, `_sum`, `_count`) |
| `banking_outbox_published_total` | Counter | — | `event_type` | Integration events successfully published from transactional outbox |
| `banking_outbox_failed_total` | Counter | — | `event_type`, `dead_lettered` (`true` \| `false`) | Failed outbox publish attempts and dead-letter transitions |
| `banking_notifications_processed_total` | Counter | — | `status` (`sent` \| `skipped` \| `dlq`) | Notification dispatch outcomes and DLQ routing count |

### PromQL Snippets for Grafana

- **Transfer throughput (RPS) by status:**
  ```promql
  sum by (status) (rate(banking_transfers_total[1m]))
  ```
- **Transfer failure + indeterminate rate (%):**
  ```promql
  100 * sum(rate(banking_transfers_total{status!="completed"}[5m]))
    / clamp_min(sum(rate(banking_transfers_total[5m])), 1e-9)
  ```
- **p95 transfer execution duration (seconds):**
  ```promql
  histogram_quantile(0.95, sum by (le) (rate(banking_transfer_duration_seconds_bucket[5m])))
  ```
- **HTTP request rate & p95 latency per service (ASP.NET Core instrumentation):**
  ```promql
  sum by (job) (rate(http_server_request_duration_seconds_count[1m]))
  ```
  ```promql
  histogram_quantile(0.95, sum by (job, le) (rate(http_server_request_duration_seconds_bucket[5m])))
  ```
- **Outbox publish vs failure rate:**
  ```promql
  sum by (event_type) (rate(banking_outbox_published_total[5m]))
  ```
  ```promql
  sum by (event_type, dead_lettered) (rate(banking_outbox_failed_total[5m]))
  ```
- **Notification processing by outcome (`sent`, `skipped`, `dlq`):**
  ```promql
  sum by (status) (rate(banking_notifications_processed_total[5m]))
  ```

---

## 3. Kubernetes Probes (R3)

| Endpoint | Purpose | Checks Performed | Status Codes |
|---|---|---|---|
| `GET /health/live` | Liveness probe | Process alive only (zero DB / RabbitMQ calls) | `200 OK` |
| `GET /health/ready` | Readiness probe | PostgreSQL + RabbitMQ (+ consumer connected on `notification-service` / `notification-worker`) | `200 OK` / `503 Service Unavailable` |
| `GET /health` | Backward-compatible readiness | Identical to `/health/ready` (Compose healthchecks & gateway) | `200 OK` / `503 Service Unavailable` |

### Sample Kubernetes Pod Probes (`transaction-service`, port `8080`)

```yaml
livenessProbe:
  httpGet:
    path: /health/live
    port: 8080
  initialDelaySeconds: 10
  periodSeconds: 10
  timeoutSeconds: 2
  failureThreshold: 3

readinessProbe:
  httpGet:
    path: /health/ready
    port: 8080
  initialDelaySeconds: 5
  periodSeconds: 5
  timeoutSeconds: 3
  failureThreshold: 3
```

---

## 4. Structured JSON Console Logging (R4 / Loki)

`AddBankingObservability` enables `AddJsonConsole` automatically when `ASPNETCORE_ENVIRONMENT` is not `Development` (and can be explicitly overridden via `Logging:UseJsonConsole=true|false`).

- **Timestamp:** UTC (`yyyy-MM-ddTHH:mm:ss.fffZ`).
- **Scopes (`IncludeScopes = true`):** `CorrelationIdMiddleware` attaches `CorrelationId`, `TraceId`, and `ServiceName` to every HTTP request scope; outbox processors and RabbitMQ consumers attach `CorrelationId` per message.
- **Security:** Tokens, passwords, and `X-Internal-Api-Key` headers are never logged.
