# R2 — Lab 4 AI Usage Log

- **Assistant:** Copilot SDK in VS Code.
- **Scope:** Frontend health visibility and correlation ID support aligned with
  the Lab 4 observability specification.
- **Tools used:** Workspace read/search tools, patch-based editing, PowerShell,
  npm, TypeScript, Vite, Vitest, and the session todo store.
- **Delegated work:** None.
- **Prompt summary:** Add frontend observability affordances without exposing
  internal metrics, prepare a role report with commit and PR breakdowns, keep
  all changes outside `backend/`, and log AI usage here.
- **Decisions:** Generate `X-Correlation-Id` per request and display request
  IDs with API errors; query only public health routes; keep `/metrics`,
  `/health/live`, and `/health/ready` behind their documented private-network
  boundaries.
- **Verification:** `Set-Location frontend; npm run build` passed;
  `Set-Location frontend; npm test` passed (2 files, 5 tests);
  `git diff --check` passed. Live gateway and Prometheus scrape checks were not
  performed.
- **Sensitive data:** No credentials or private local paths are recorded.
