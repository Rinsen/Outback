# HARD-008 · [P3] Self-service password reset

**Area:** 3 · Security Hardening

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/Controllers/IdentityController.cs` (admin reset only) · `src/OutbackApp/Rinsen.IdentityProvider/UserService.cs`
- **Problem:** There is no self-service password reset; only an admin can change a password. A real IdP needs a user-driven reset flow.
- **Acceptance criteria:**
  - [ ] A reset flow (email link or code) that is single-use, short-lived, and rate-limited
  - [ ] The reset token is high-entropy, stored hashed, and bound to the account
  - [ ] On success, the password is re-hashed (current KDF) and active sessions/refresh tokens are optionally revoked
  - [ ] Enumerating attacks are prevented (uniform response for unknown accounts)
  - [ ] Tests: valid reset works; expired/replayed token rejected; unknown account indistinguishable
- **References:** OWASP Authentication Cheat Sheet
