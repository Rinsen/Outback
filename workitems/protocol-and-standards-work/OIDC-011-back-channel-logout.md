# OIDC-011 · [P2] Implement back-channel logout

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/WellKnown/OpenIdConfiguration.cs:37–41` (declared, unimplemented) · `src/OutbackApp/Rinsen.IdentityProvider/UserActivityService.cs` (session revocation exists, no notification)
- **Problem:** `backchannel_logout_supported` is declared in the model but nothing implements it. There is no mechanism to notify RPs when a session ends (password change, admin revocation, logout).
- **Acceptance criteria:**
  - [ ] On session end, POST a signed `logout_token` (JWT) to each client's `backchannel_logout_uri`
  - [ ] `logout_token` carries `sid`, `sub`, `iss`, `aud`, `events={"http://schemas.openid.net/event/backchannel-logout"}`
  - [ ] Clients must be configured with a `backchannel_logout_uri`; delivery failures are logged and retried per policy
  - [ ] Discovery advertises `backchannel_logout_supported` and `backchannel_logout_session_supported`
  - [ ] Tests: session end triggers a correctly-signed `logout_token` to the registered URI
- **References:** OIDC Back-Channel Logout 1.0
