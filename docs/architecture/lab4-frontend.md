# R2 Report — Frontend for Lab 4

**Course:** Cloud and GRID Technologies  
**Topic:** Online Banking System — frontend observability support  
**Role:** R2 — Frontend / QA / Load  
**Milestone:** Lab 4 — Cloud Resource Management / Observability

## 1. Goal and outcome

The frontend changes support client-side API availability checks and
correlation of errors with server logs, in line with the
[Lab 4 observability specification](lab4-observability.md):

- every HTTP request includes `X-Correlation-Id`; API errors display this ID
  so the corresponding structured log entry can be found;
- the top bar checks the public `GET /health` endpoint;
- the service status page queries gateway health-check routes and displays
  service status and dependencies when the current topology exposes them;
- the UI does not call `/metrics` or expose internal logs, secrets, or metrics
  from the private network.

`/health/live` and `/health/ready` are intended for direct internal Kubernetes
or service probes and should not be exposed through the public frontend
gateway. Prometheus should scrape `/metrics` directly on the private network,
as the public gateway returns `403`. Therefore, the browser does not include a
Grafana clone or a public metrics proxy. This preserves the defined security
boundary.

## 2. Correlation and health-check flow

```mermaid
sequenceDiagram
    participant B as Browser / React
    participant G as API Gateway
    participant S as API Service
    participant L as Structured logs
    B->>G: Request + X-Correlation-Id
    G->>S: Forward correlation ID
    S->>L: CorrelationId + TraceId + ServiceName
    S-->>B: Response / ProblemDetails
    B-->>B: Show request ID on API error
```

The frontend generates a separate correlation ID for each request; the gateway
forwards it to the service. An error message preserves the ProblemDetails
response and includes the correlation ID when the server returns an error.
User-entered text and tokens are not logged by the frontend.

## 3. Instructions and related documents

- User and developer instructions:
  [frontend/README.md](../../frontend/README.md).
- Observability contract: [lab4-observability.md](lab4-observability.md).
- AI usage disclosure: [R2 AI log](../ai-logs/r2-frontend/lab4-frontend.md).
