# OIDC-010 · [P2] Implement the token revocation endpoint (RFC 7009)

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs` (no action) · `src/Outback/Rinsen.Outback/Accessors/` (no revocation accessor)
- **Problem:** No `/oauth/revoke`. A client cannot revoke its own refresh token (or access token); only the admin API can. RFC 7009 is a standard, expected endpoint.
- **Acceptance criteria:**
  - [ ] `POST /oauth/revoke` accepts `token` + `token_type_hint` and authenticates the client
  - [ ] Revoking a refresh token marks the grant (and, per policy, its family) as resolved so it can no longer be used
  - [ ] Revoking an unknown/already-revoked token returns `200` (RFC 7009 §2.1)
  - [ ] Discovery advertises `revocation_endpoint` and `revocation_endpoint_auth_methods_supported`
  - [ ] Tests: revoke → subsequent refresh fails; double-revoke → 200; wrong client → 400/401
- **References:** RFC 7009, RFC 8414 §5 (metadata)
