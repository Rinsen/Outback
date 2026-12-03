# STD-002 · [P3] DPoP (RFC 9449)

**Area:** 2 · Modern Standards

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs` · `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs`
- **Problem:** No Demonstrable Proof of Possession. DPoP binds the access token to a client-held key, mitigating token-theft/replay for public clients. It is the modern token-binding standard.
- **Acceptance criteria:**
  - [ ] Clients may present a `DPoP` proof (JWT) at the token endpoint; the AS binds the token to the `cnf` (DPoP key) claim
  - [ ] Resource requests must present a matching `DPoP` proof; mismatch → `400 invalid_dpop_proof`
  - [ ] DPoP key rotation via `dpop_jkt` is supported
  - [ ] Discovery advertises `dpop_signing_alg_values_supported`
  - [ ] Tests: valid proof accepted; tampered/replayed proof rejected; key rotation works
- **References:** RFC 9449
