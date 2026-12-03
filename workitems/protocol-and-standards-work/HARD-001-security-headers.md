# HARD-001 · [P2] Send security headers (CSP, HSTS, framing, referrer)

**Area:** 3 · Security Hardening

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/Program.cs` (no header middleware) · `src/OutbackApp/Rinsen.Outback.App/Startup.cs` · `src/Admin` (CSP-ready per ADM-021)
- **Problem:** No `Content-Security-Policy`, `frame-ancestors`/`X-Frame-Options`, `Referrer-Policy`, `X-Content-Type-Options`, or **HSTS** is sent anywhere. The admin app is already CSP-ready (ADM-005/ADM-021) but the headers are never emitted.
- **Acceptance criteria:**
  - [ ] A header middleware (or LB config) sets: `Content-Security-Policy` (the ADM-021 policy), `Referrer-Policy: strict-origin-when-cross-origin`, `X-Content-Type-Options: nosniff`, `frame-ancestors 'none'`
  - [ ] `app.UseHsts()` is enabled for non-development
  - [ ] `Set-Cookie` for the session cookie is `Secure` in production
  - [ ] Tests / manual: headers present on HTML and API responses; HSTS present over HTTPS
- **References:** OWASP Secure Headers Project, ADM-021
