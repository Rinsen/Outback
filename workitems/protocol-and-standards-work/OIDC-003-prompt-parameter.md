# OIDC-003 · [P1] Support the `prompt` parameter

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Done
- **Location:** `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs` (no `prompt`) · `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs:39–132`
- **Problem:** `AuthorizeModel` has no `prompt`. `prompt=none` is essential for silent SPA re-authentication and session detection; `prompt=login` forces re-authentication; `prompt=consent` forces the consent screen. None are available.
- **Acceptance criteria:**
  - [x] `AuthorizeModel` accepts `prompt` (space-delimited: `none`, `login`, `consent`, `select_account`)
  - [x] `prompt=none` with a valid existing session issues a code without any UI; with no session it returns `error=login_required` (or `consent_required` / `interaction_required` per context)
  - [x] `prompt=login` forces re-credentials even when a session exists
  - [x] `prompt=consent` forces the consent screen even when a saved consent exists
  - [x] Unknown/unsupported value → `error=invalid_request`
  - [x] Tests: each prompt value behaves as specified; `prompt=none` without a session → `login_required`
- **References:** OIDC Core §3.1.2.1
