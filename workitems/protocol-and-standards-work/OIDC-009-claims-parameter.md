# OIDC-009 · [P2] Support the `claims` parameter

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs` (no `claims`) · `src/OutbackApp/Rinsen.IdentityProvider/Outback/UserInfoAccessor.cs:24–75`
- **Problem:** No way to request specific or essential claims. `UserInfoAccessor` returns a fixed set based on scope; there is no `claims` request parameter (JSON or URI) and no `essential` handling.
- **Acceptance criteria:**
  - [ ] `AuthorizeModel` accepts `claims` (JSON object or URI)
  - [ ] Requested optional claims are included in the ID token; `essential:true` claims that cannot be satisfied → `error=invalid_request` (or omitted per policy, documented)
  - [ ] Claims are still gated by the granted scopes
  - [ ] Tests: requested claim present; essential-but-unavailable → correct behavior
- **References:** OIDC Core §5.5
