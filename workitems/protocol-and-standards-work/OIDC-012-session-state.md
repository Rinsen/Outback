# OIDC-012 · [P3] Populate `session_state`

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Done
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs` (`BuildCodeResponse`, `SessionState = null`) · `src/Outback/Rinsen.Outback/SessionState.cs` (new)
- **Problem:** The code response set `SessionState = null` (both the `form_post` view model and, previously, no `session_state` in the redirect). OIDC Session Management expects a `session_state` value so RPs can detect session changes across tabs.
- **Acceptance criteria:**
  - [x] `session_state` is a non-empty, per-session value derived from `sid`/session
  - [x] Present in both the redirect and `form_post` responses
  - [x] Test: `session_state` is non-empty and stable for the session
- **Implementation:** A new `SessionState` helper (`src/Outback/Rinsen.Outback/SessionState.cs`) derives the opaque `session_state` value from the session identifier (the `sid` claim) as the base64url encoding of its SHA-256 hash (OIDC Session Management 1.0 §2.1). The value is stable for the session (the same `sid` always yields the same value) and different for different sessions, letting a Relying Party detect when the session changes; hashing keeps the raw session identifier opaque to the RP. `OAuthController` now computes it from the authenticated principal's `sid` claim in both the `Authorize` action and the `Consent` action (the consent flow that issues the code) and passes it to `BuildCodeResponse`, which includes it in both response modes: as the `session_state` query parameter in the redirect response (via `BuildRedirectUri`) and as the `session_state` field of the `form_post` view model (`AuthorizeResponse.SessionState`, rendered by the existing `Authorize.cshtml`). When the session has no `sid`, the value is omitted.
- **Tests:** `tests/Rinsen.Outback.Tests/OAuthSessionStateTests.cs` — controller-level: the redirect response carries a non-empty `session_state`; the same session yields a stable (identical) `session_state` across requests; different sessions yield different values; the `form_post` response model carries a non-empty `session_state`. Unit-level: `SessionState.Create` is non-empty for a session, stable for the same session, differs across sessions, and returns null for a null/empty session identifier.
- **References:** OIDC Session Management 1.0 §2.1
