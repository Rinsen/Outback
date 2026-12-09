# OIDC-006 · [P1] Issue the `at_hash` claim

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Done
- **Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:37–97,136–187`
- **Problem:** `at_hash` is not computed. It binds the ID token to the access token (left half of SHA-256 of the ASCII access token, base64url). Recommended by OIDC and expected by many RPs.
- **Acceptance criteria:**
  - [x] When an access token is issued alongside the ID token, `at_hash` is present
  - [x] `at_hash` = base64url(left half of SHA-256(ASCII(access_token)))
  - [x] Absent (or omitted) when no access token is present
  - [x] Test: recompute `at_hash` from the returned access token and assert equality
- **Implementation:** `TokenService.CreateIdentityToken` now receives the access token and emits `at_hash` via `ComputeAtHash` (base64url of the left half of `SHA-256(ASCII(access_token))`). The claim is omitted when no access token is supplied. Both the authorization-code and refresh-token flows pass the access token. `StandardClaims.AccessTokenHash` ("at_hash") added and excluded from the user-info claim copy-through.
- **Tests:** `tests/Rinsen.Outback.Tests/TokenAtHashTests.cs` (at_hash present + matches recomputed value for both flows; 16-byte base64url shape). `tests/Rinsen.Outback.Tests/AuthorizationCodeGrant.cs` integration test updated to expect the new claim and verify it.
- **References:** OIDC Core §2.5 (at_hash)
