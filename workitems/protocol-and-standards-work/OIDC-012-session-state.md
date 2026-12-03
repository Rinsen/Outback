# OIDC-012 · [P3] Populate `session_state`

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs:115–122` (hardcoded `SessionState = null`)
- **Problem:** The `form_post` response sets `SessionState = null`. OIDC Session Management expects a `session_state` value so RPs can detect session changes across tabs.
- **Acceptance criteria:**
  - [ ] `session_state` is a non-empty, per-session value derived from `sid`/session
  - [ ] Present in both the redirect and `form_post` responses
  - [ ] Test: `session_state` is non-empty and stable for the session
- **References:** OIDC Session Management 1.0
