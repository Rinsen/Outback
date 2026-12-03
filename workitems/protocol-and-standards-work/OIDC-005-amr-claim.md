# OIDC-005 · [P1] Issue the `amr` claim (authentication methods)

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:136–187` · `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs:160–207` · `src/Outback/Rinsen.Outback/Claims/StandardClaims.cs:251` (defined, unused)
- **Problem:** The ID token never carries `amr`. The system already distinguishes password-only login from TOTP login (`ConfirmTotpCode` vs `LoginAsync`), but that fact is lost — a token cannot prove 2FA was used. This is the highest-value claim gap given TOTP is implemented.
- **Acceptance criteria:**
  - [ ] Login records the method(s) used (e.g. `pwd`, `otp`) on the session/principal
  - [ ] The ID token includes `amr` as a JSON array (e.g. `["pwd","otp"]`)
  - [ ] A password-only login yields `amr=["pwd"]`; a TOTP login yields `amr=["pwd","otp"]`
  - [ ] Tests: assert `amr` content for both paths
- **References:** OIDC Core §2.5 (amr), IANA OAuth Authentication Method References
