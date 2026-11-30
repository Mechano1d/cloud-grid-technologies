# R2 — Lab 3 AI Usage Log

- **Assistant:** Copilot SDK in VS Code.
- **Scope:** Compatibility of the frontend with Lab 2 modular monolith and Lab
  3 microservices through the common API Gateway.
- **Tools used:** Workspace read/search tools, patch-based editing, PowerShell,
  npm, TypeScript, Vite, Vitest, and the session todo store.
- **Delegated work:** None.
- **Prompt summary:** Implement the documented Lab 3 frontend-facing features,
  document topology usage, prepare a role report with commit and PR breakdowns,
  keep all changes outside `backend/`, and log AI usage here.
- **Decisions:** Keep a single public API client and avoid service-specific
  browser URLs, internal credentials, or direct database access. Do not report
  unmeasured RPS/latency/resource results as benchmark findings.
- **Verification:** `Set-Location frontend; npm run build` passed;
  `Set-Location frontend; npm test` passed (2 files, 5 tests);
  `git diff --check` passed. Live validation against both Compose topologies
  and load benchmarking were not performed.
- **Sensitive data:** No credentials or private local paths are recorded.
