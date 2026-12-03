# HARD-009 · [P3] Email confirmation flow

**Area:** 3 · Security Hardening

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/UserInfoAccessor.cs:56–58` (`EmailConfirmed` stored, never set) · `src/OutbackApp/Rinsen.IdentityProvider/Identity.cs`
- **Problem:** `EmailConfirmed` is stored and surfaced as `email_verified`, but there is no flow to actually confirm an address, so it is always false.
- **Acceptance criteria:**
  - [ ] A confirmation flow (single-use, short-lived token) sets `EmailConfirmed = true`
  - [ ] `email_verified` in the ID token / userinfo reflects the real state
  - [ ] Re-confirmation on email change re-opens the unconfirmed state
  - [ ] Tests: confirm → `email_verified=true`; unconfirmed account → `false`
- **References:** OIDC Core §2 (email, email_verified)
