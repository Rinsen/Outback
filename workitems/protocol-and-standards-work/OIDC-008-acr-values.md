# OIDC-008 · [P2] Support `acr_values`

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs` (no `acr_values`) · `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs`
- **Problem:** No ACR concept. Even with TOTP available, a client cannot request "authentication at level 2FA". `acr_values` on the request and `acr` in the ID token are the standard mechanism.
- **Acceptance criteria:**
  - [ ] `AuthorizeModel` accepts `acr_values` (space-delimited)
  - [ ] Define ACR levels (e.g. `0`=password, `1`=password+2FA); map to the login flow
  - [ ] When the requested ACR cannot be met, return `error=interaction_required` (or force the stronger flow)
  - [ ] The ID token includes `acr` reflecting the achieved level
  - [ ] Tests: requesting a higher ACR forces 2FA; unmet ACR → correct error
- **References:** OIDC Core §3.1.2.1, §2.5 (acr)
