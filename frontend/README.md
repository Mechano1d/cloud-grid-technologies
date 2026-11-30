# Online Banking — frontend guide (R2)

React 19 + TypeScript web client for the Lab 2 modular monolith and Lab 3
microservices API. The client follows
[`lab2-monolith.yaml`](../docs/openapi/lab2-monolith.yaml) and
[`lab3-microservices.yaml`](../docs/openapi/lab3-microservices.yaml); the
architecture and observability boundaries are documented in
[`lab2-domain-spec.md`](../docs/architecture/lab2-domain-spec.md),
[`lab3-microservices-comparison.md`](../docs/architecture/lab3-microservices-comparison.md),
and [`lab4-observability.md`](../docs/architecture/lab4-observability.md).

## Developer guide

### Requirements

- Node.js 22 or newer and npm.
- Docker Engine + Compose v2 for a full local stack.

### Start a complete backend stack

From the repository root, configure `.env` from `.env.example` and provide
local development secrets. Do not commit `.env`:

```powershell
Copy-Item .env.example .env
```

Start **one** architecture at a time; both publish the gateway on port 8080:

```powershell
# Lab 2: modular monolith, PostgreSQL, RabbitMQ, worker, gateway and frontend
docker compose up --build

# Or Lab 3: four microservices, four service databases, RabbitMQ, gateway and frontend
docker compose -f docker-compose.microservices.yml up --build
```

The root Compose files build the frontend with `VITE_API_BASE_URL=/`. Nginx
serves the SPA and the API gateway routes browser requests through the same
origin, so CORS is not needed for this deployment. The existing gateway,
backend, databases, and service topology are managed outside the frontend role;
the frontend changes do not modify `backend/` or the Compose stacks.

### Run the frontend separately

Run the API/gateway first. In a separate PowerShell terminal:

```powershell
cd frontend
npm ci
npm run dev
```

Open `http://localhost:5173`. By default, Vite sends requests to
`http://localhost:8080`. To use another browser-reachable API URL, set
`VITE_API_BASE_URL` before starting Vite:

```powershell
$env:VITE_API_BASE_URL = "http://localhost:8080"
npm run dev
```

The API must allow `http://localhost:5173` in its CORS configuration. In
`frontend/docker-compose.yml`, `VITE_API_BASE_URL` is embedded during the image
build; it is not a runtime setting:

```powershell
$env:VITE_API_BASE_URL = "http://localhost:8080"
docker compose -f frontend/docker-compose.yml up --build
```

Never put credentials, tokens, or other secrets in `VITE_*` variables; they
are public in the generated browser bundle.

### Checks

```powershell
cd frontend
npm test
npm run build
```

Tests cover bearer-token and correlation-header propagation, RFC 7807 errors,
transfer idempotency, and empty `204 No Content` logout responses. The build
includes the TypeScript check before the Vite production bundle.

## User guide

1. **Sign in or register.** Use your registered email and password. Registration
   requires all fields. A fresh authentication session includes a rotating
   refresh token; the browser renews the short-lived access token before it
   expires.
2. **Overview and accounts.** The overview groups available balances by
   currency. In **Рахунки**, open a UAH, USD, or EUR Checking/Savings account,
   inspect balance and reserved funds, configure transfer limits, freeze or
   unfreeze the account with a reason, and view the immutable ledger. Only a
   zero-balance, zero-hold account can be closed. Administrators can create,
   capture, and release account holds; normal clients cannot perform these
   admin-only operations.
3. **KYC and sessions.** In **Профіль і безпека**, submit a passport, ID card,
   or driver-license document number and follow its review status. Administrators
   review pending documents in **Клієнти**. The session list shows active and
   recent sessions. The API supports logging out this browser and logging out
   all sessions; it does not currently expose an operation to revoke another
   listed session by its ID.
4. **Transfers.** Select an active source account, recipient IBAN, amount, and
   optional spending category/description. The API validates available funds,
   single and daily limits, account status, currency, and recipient. Third-party
   transfers above 10,000 may include a 0.5% fee capped at 100; the API response
   is authoritative. Saved payment templates can be created, executed, and
   removed from the same page. A failed transfer does not optimistically alter
   the displayed balance.
5. **History and analytics.** **Історія** filters and pages transactions; select
   a transaction to inspect category and fee details. **Аналітика** queries
   SQL-computed income, expense, fees, turnover, counts, and category breakdown
   for a selected account and a period from 1 to 24 months.
6. **Notifications.** In **Сповіщення**, browse the in-app inbox, mark items as
   read, and configure Email, SMS, Push, In-App channels and the minimum amount
   threshold.
7. **Health and support.** The top bar checks the public `/health` endpoint;
   **Стан сервісів** also checks public service-health routes where the selected
   topology exposes them. Errors include a request correlation ID when the API
   returns a problem, which helps a developer trace the request in server logs.
   `/metrics` is intentionally blocked at the public gateway: Prometheus
   scrapes it from the private network. The browser does not display internal
   logs, metrics, or liveness endpoints.
8. **Sign out.** Use the profile control to revoke the current refresh session.
   From **Профіль і безпека**, choose **Вийти з усіх пристроїв** to revoke all
   sessions. Access and refresh tokens are stored in browser local storage for
   this lab client; do not use a shared device and sign out when finished.

Role-based controls in the web client are only a usability layer. The API must
enforce authorization for every protected route. Do not use development demo
accounts in a deployed environment.
