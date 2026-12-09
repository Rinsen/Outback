# HARD-006 · [P2] Signing-key rotation

**Area:** 3 · Security Hardening

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/TokenSigningAccessor.cs` · `src/Outback/Rinsen.Outback/Models/EllipticCurveJsonWebKeyModel.cs` (single `kid`) · `src/Outback/Rinsen.Outback/Controllers/WellKnownController.cs:119–128`
- **Problem:** A single ES256 key is used with no rotation story. JWKS serves one `kid`; there is no mechanism to rotate the signing key without invalidating every RP's cached key.
- **Acceptance criteria:**
  - [ ] Support multiple signing keys; JWKS returns all active public keys with distinct `kid`s
  - [ ] A rotation flow: add new key → sign with new key → keep old key for verification → retire old key
  - [ ] Tokens carry a `kid` in the JWT header matching the JWKS entry
  - [ ] RPs can validate across the overlap window
  - [ ] Tests: two keys in JWKS; a token signed with the new key validates; retired key is rejected
- **References:** RFC 7517 (JWKS), RFC 7515 (JWS header `kid`)
