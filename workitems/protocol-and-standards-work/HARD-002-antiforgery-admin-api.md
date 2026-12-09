# HARD-002 · [P2] Antiforgery on the admin API mutating endpoints

**Area:** 3 · Security Hardening

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/ApiControllers/UserController.cs` · `ClientController.cs` · `ScopeController.cs` · `AdminController.cs` (no antiforgery)
- **Problem:** All mutating admin endpoints rely solely on `SameSite=Lax`. `SameSite` is a browser heuristic, not a robust CSRF control (it does not stop same-site attacks). The Identity forms already use `[ValidateAntiForgeryToken]`; the API does not.
- **Acceptance criteria:**
  - [ ] `[AutoValidateAntiforgeryToken]` (or `[ValidateAntiForgeryToken]`) on all `POST/PUT/DELETE` admin endpoints
  - [ ] The admin UI obtains and sends the antiforgery token (cookie + header) on mutating calls
  - [ ] A cross-site forged mutation is rejected (400)
  - [ ] Tests: request without a valid token → 400; with token → succeeds
- **References:** ASP.NET Core Antiforgery, ADM-019
