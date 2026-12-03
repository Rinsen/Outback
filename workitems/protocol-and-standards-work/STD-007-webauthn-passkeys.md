# STD-007 · [P3] WebAuthn / FIDO2 passkeys

**Area:** 2 · Modern Standards

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/LocalAccounts/LocalAccount.cs` (TOTP only) · `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs`
- **Problem:** The only MFA is TOTP. WebAuthn/passkeys are the direction of travel for phishing-resistant authentication and are now expected in a modern IdP.
- **Acceptance criteria:**
  - [ ] A user can register a passkey (WebAuthn `create`) bound to their account
  - [ ] Login/2FA accepts a WebAuthn `assertion` as a valid `amr` method (`["webauthn"]`)
  - [ ] Credential public keys stored (encrypted at rest, consistent with the TOTP-secret boundary)
  - [ ] `amr` reflects the WebAuthn method (see OIDC-005)
  - [ ] Tests: register → authenticate round-trip; replayed assertion rejected; `amr` includes `webauthn`
- **References:** W3C WebAuthn Level 2, FIDO2
