# HARD-005 · [P2] Audit-log admin TOTP enable/disable and password resets

**Area:** 3 · Security Hardening

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/ApiControllers/UserController.cs:94–118` · `src/OutbackApp/Rinsen.IdentityProvider/UserService.cs:182–211` (no `AuditLog`) · `src/OutbackApp/Rinsen.IdentityProvider/AuditLogging/AuditLog.cs`
- **Problem:** The self-service path logs `TotpEnabled`; the admin path (enable/disable, re-fetch secret, password reset) leaves no audit trail. An admin changing a user's 2FA is currently untraceable.
- **Acceptance criteria:**
  - [ ] Admin TOTP enable/disable/rotate and password reset emit `AuditLog` events
  - [ ] Events record the acting admin's identity (add an actor column or embed it in `Details`)
  - [ ] The Base32 TOTP secret value never reaches a log
  - [ ] Tests: each admin action produces an audit row with the actor; no secret in the log
- **References:** ADM-024, ADM-025
