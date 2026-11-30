# R2 — Lab 2 AI Usage Log

- **Assistant:** Copilot SDK in VS Code.
- **Scope:** React/TypeScript frontend support for the Lab 2 domain specification.
- **Tools used:** Workspace read/search tools, patch-based editing, PowerShell,
  npm, TypeScript, Vite, Vitest, and the session todo store.
- **Delegated work:** None.
- **Prompt summary:** Implement the frontend-facing Lab 2 workflows, document
  developer and end-user operation, prepare a role report with commit and PR
  breakdowns, keep all changes outside `backend/`, and log AI usage here.
- **Decisions:** Follow only documented public API routes; keep authorization
  and business invariants server-side; do not fabricate an API for revoking
  another session by ID; preserve the gateway's private metrics boundary.
- **Verification:** `Set-Location frontend; npm run build` passed;
  `Set-Location frontend; npm test` passed (2 files, 5 tests);
  `git diff --check` passed. No live Lab 2 stack integration run was performed.
- **Sensitive data:** No credentials or private local paths are recorded.
