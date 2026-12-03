# OIDC-007 · [P1] Issue the `sid` claim

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:136–187` · `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs:249–274` (session id generated for the cookie, not the token)
- **Problem:** `LoginService` generates a `sessionId` for the cookie principal, but the ID token has no `sid`. `sid` is the standard session identifier used for session management and is REQUIRED for back-channel logout (OIDC-011).
- **Acceptance criteria:**
  - [ ] The ID token includes `sid` (a unique, opaque session identifier)
  - [ ] `sid` is stable across the session (refresh of the ID token keeps the same `sid`)
  - [ ] `sid` is high-entropy and not guessable
  - [ ] Tests: `sid` present; same `sid` across a refresh; different `sid` for a new session
- **References:** OIDC Core §2.5 (sid), OIDC Session Management 1.0
