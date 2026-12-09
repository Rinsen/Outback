# OIDC-007 · [P1] Issue the `sid` claim

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Done
- **Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:136–187` · `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs:249–274` (session id generated for the cookie, not the token)
- **Problem:** `LoginService` generates a `sessionId` for the cookie principal, but the ID token has no `sid`. `sid` is the standard session identifier used for session management and is REQUIRED for back-channel logout (OIDC-011).
- **Acceptance criteria:**
  - [x] The ID token includes `sid` (a unique, opaque session identifier)
  - [x] `sid` is stable across the session (refresh of the ID token keeps the same `sid`)
  - [x] `sid` is high-entropy and not guessable
  - [x] Tests: `sid` present; same `sid` across a refresh; different `sid` for a new session
- **Implementation:** The `sid` generated at login (`LoginService`, 32 base64url chars from `RandomNumberGenerator`) is now carried on the session principal into the code grant (`AuthorizationCodeGrant.SessionId`, persisted in `OutbackCodeGrants.SessionId`) and emitted as the ID token's `sid` claim by `TokenService.CreateIdentityToken`. Refresh-token grants carry the session id too (`RefreshTokenGrant.SessionId`, persisted in `OutbackRefreshTokenGrants.SessionId`): `RefreshTokenGrantTypeHandler.CreateNewRefreshTokenAsync` copies it to rotated grants, so a refresh of the ID token keeps the same `sid`. The claim is omitted when the session did not record one, and `sid` is excluded from the user-info claim copy-through.
- **Tests:** `tests/Rinsen.Outback.Tests/TokenSidTests.cs` (sid present in both flows; omitted when empty; rotated refresh grant keeps the sid). `tests/Rinsen.Outback.Tests/OAuthSidTests.cs` (authorize endpoint captures the session's sid into the code grant; omitted when the session has none). `tests/Rinsen.IdentityProvider.Tests/LoginSidTests.cs` (login records a non-empty sid; a new login gets a different sid; code/refresh grant round-trips).
- **References:** OIDC Core §2.5 (sid), OIDC Session Management 1.0
