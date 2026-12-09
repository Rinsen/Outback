# OIDC-010 · [P2] Implement the token revocation endpoint (RFC 7009)

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Done
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs` (no action) · `src/Outback/Rinsen.Outback/Accessors/` (no revocation accessor)
- **Problem:** No `/oauth/revoke`. A client cannot revoke its own refresh token (or access token); only the admin API can. RFC 7009 is a standard, expected endpoint.
- **Acceptance criteria:**
  - [x] `POST /oauth/revoke` accepts `token` + `token_type_hint` and authenticates the client
  - [x] Revoking a refresh token marks the grant (and, per policy, its family) as resolved so it can no longer be used
  - [x] Revoking an unknown/already-revoked token returns `200` (RFC 7009 §2.1)
  - [x] Discovery advertises `revocation_endpoint` and `revocation_endpoint_auth_methods_supported`
  - [x] Tests: revoke → subsequent refresh fails; double-revoke → 200; wrong client → 400/401
- **Implementation:** `OAuthController` now exposes `POST /oauth/revoke` (OIDC-010, RFC 7009). A new `RevokeModel` (`src/Outback/Rinsen.Outback/Models/RevokeModel.cs`) binds `token` (required) and `token_type_hint` (optional), plus `client_id`/`client_secret` for form-based client authentication. `ClientIdentityHelper.GetClientIdentity` was refactored to a shared core so it accepts both `TokenModel` and `RevokeModel` (Basic auth header or post parameters, as on the token endpoint). The endpoint authenticates the client via `ClientService.GetClient` (a failed authentication is a `400 invalid_client`, per RFC 7009 §2.1) and then calls the new `IRefreshTokenGrantAccessor.RevokeRefreshTokenAsync(token, clientId)`. That accessor method looks the grant up by token value **without** consuming it, verifies client ownership, and only then marks the grant (and, per the codebase's token-family policy, its rotation family) as resolved — a legacy grant without a family id revokes only itself. A token that belongs to a different client is returned untouched and the endpoint rejects it with `400 invalid_grant` (consistent with the refresh flow's client-ownership check); an unknown token and an already-revoked token both return `200` so the response does not reveal which tokens exist (RFC 7009 §2.1). The discovery document now advertises `revocation_endpoint` (`WellKnownController`) and `revocation_endpoint_auth_methods_supported` (mirroring the token endpoint's auth methods, driven by the same `IOutbackConfigurationAccessor` flags).
- **Tests:** `tests/Rinsen.Outback.Tests/OAuthRevokeTests.cs` (revoking a valid token returns `200` and a subsequent refresh of the same token fails with `invalid_grant`; double-revoke returns `200`; a different client revoking the token returns `400 invalid_grant`; an unknown token returns `200`). `tests/Rinsen.Outback.Tests/WellKnownEndpoint.cs` (`RevocationEndpoint_IsAdvertised`: the discovery document advertises `revocation_endpoint` and both `client_secret_basic`/`client_secret_post` in `revocation_endpoint_auth_methods_supported`).
- **References:** RFC 7009, RFC 8414 §5 (metadata)
