# OIDC-008 · [P2] Support `acr_values`

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Done
- **Location:** `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs` (no `acr_values`) · `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs`
- **Problem:** No ACR concept. Even with TOTP available, a client cannot request "authentication at level 2FA". `acr_values` on the request and `acr` in the ID token are the standard mechanism.
- **Acceptance criteria:**
  - [x] `AuthorizeModel` accepts `acr_values` (space-delimited)
  - [x] Define ACR levels (e.g. `0`=password, `1`=password+2FA); map to the login flow
  - [x] When the requested ACR cannot be met, return `error=interaction_required` (or force the stronger flow)
  - [x] The ID token includes `acr` reflecting the achieved level
  - [x] Tests: requesting a higher ACR forces 2FA; unmet ACR → correct error
- **Implementation:** A new `AcrValues` helper (`src/Outback/Rinsen.Outback/AcrValues.cs`) defines the two levels — `0` (password) and `1` (password + 2FA) — and the validation/comparison logic. `AuthorizeModel` now binds `acr_values`; unknown values are an `invalid_request`. `LoginService` records the achieved level as the session's `acr` claim at login (`pwd` → `0`, `pwd`+`otp` → `1`). When the session's `acr` does not meet the requested level, `OAuthController.Authorize` ends the session and challenges to login (forcing the stronger flow); with `prompt=none` it returns `login_required`/`interaction_required`; and an `acr_reauth` marker on the login return URL makes a second unmet attempt return `interaction_required` instead of re-challenging forever. The achieved level is captured on `AuthorizationCodeGrant.Acr` (persisted in `OutbackCodeGrants.Acr`) and emitted as the ID token's `acr` claim by `TokenService.CreateIdentityToken` (omitted when the session did not record one; the refresh-token flow omits it, consistent with `auth_time`/`amr`).
- **Tests:** `tests/Rinsen.Outback.Tests/TokenAcrTests.cs` (acr present in the ID token for level 0 and 1; omitted when empty; refresh flow omits it). `tests/Rinsen.Outback.Tests/OAuthAcrTests.cs` (met ACR issues a code; a higher requested ACR signs out and challenges with the `acr_reauth` marker; unmet ACR with `prompt=none` returns `login_required`/`interaction_required`; a second unmet attempt with the marker returns `interaction_required`; unknown `acr_values` is `invalid_request`). `tests/Rinsen.IdentityProvider.Tests/LoginAcrTests.cs` (password-only login records `acr=0`; TOTP login records `acr=1`; code-grant round-trip).
- **References:** OIDC Core §3.1.2.1, §2.5 (acr)
