# HARD-004 · [P2] Rate-limit the admin API mutating endpoints

**Area:** 3 · Security Hardening

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/ApiControllers/UserController.cs:80–118` (no `[EnableRateLimiting]`) · `src/Outback/Rinsen.Outback/RateLimiting.cs`
- **Problem:** The anonymous credential endpoints are throttled (SEC-016), but the admin API (password reset, TOTP enable/disable, revoke-all) has no throttle. It is an authenticated-abuse surface.
- **Acceptance criteria:**
  - [ ] A dedicated admin rate-limit policy (or reuse of `credentials`) is applied to the mutating admin endpoints, at minimum `POST {id}/Password` and `POST {id}/Totp/Enable|Disable`
  - [ ] 429 is returned when the window is exceeded; limits are configurable
  - [ ] The per-IP partitioner is correct behind the load balancer (`X-Forwarded-For` already trusted in-container)
  - [ ] Test: N+1th mutating call in the window → 429
- **References:** SEC-016, ADM-025
