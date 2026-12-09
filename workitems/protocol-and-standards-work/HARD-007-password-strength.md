# HARD-007 · [P3] Password strength / breach policy

**Area:** 3 · Security Hardening

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/LocalAccounts/LocalAccountService.cs:45–75` (create) · `src/OutbackApp/Rinsen.IdentityProvider/UserService.cs` (reset)
- **Problem:** No strength or breach check on password creation or reset. Weak or previously-breached passwords are accepted.
- **Acceptance criteria:**
  - [ ] A strength policy (e.g. zxcvbn or length + complexity) is enforced on create and reset
  - [ ] Optional breach check via HIBP k-anonymity (offline-friendly, no full hash sent)
  - [ ] Weak/breached passwords are rejected with a clear, non-enumerating message
  - [ ] Tests: weak password rejected; strong accepted; breach policy honored
- **References:** OWASP Password Storage Cheat Sheet
