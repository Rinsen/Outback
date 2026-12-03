# OIDC-004 · [P1] Support `max_age` and issue `auth_time`

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs` (no `max_age`) · `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:136–187` (no `auth_time`) · `src/Outback/Rinsen.Outback/Claims/StandardClaims.cs:50` (defined, unused)
- **Problem:** No `max_age` parameter and no `auth_time` claim. `auth_time` is REQUIRED by OIDC when `max_age` is requested; it is also expected by many RPs. The login flow already knows when authentication occurred (`PrivateLogin`), but it is never recorded.
- **Acceptance criteria:**
  - [ ] `AuthorizeModel` accepts `max_age` (integer seconds)
  - [ ] When `max_age` is supplied and the last authentication is older than `max_age`, force re-authentication; otherwise reuse the session
  - [ ] The ID token includes `auth_time` (Unix seconds) reflecting the time of the last end-user authentication
  - [ ] `auth_time` is captured at `LoginService.PrivateLogin` and carried through to the code grant / ID token
  - [ ] Tests: fresh session honors `max_age`; stale session re-prompts; `auth_time` present and correct
- **References:** OIDC Core §3.1.3.4, §2.5 (auth_time)
