# HARD-003 · [P3] Fix logout CSRF (state-changing GET)

**Area:** 3 · Security Hardening

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/Controllers/IdentityController.cs:317–321` · `src/OutbackApp/Rinsen.Outback.App/Views/Identity/Index.cshtml:35` · `src/Admin/js/layout.js:37–39`
- **Problem:** `GET /Identity/Logout` with no antiforgery token lets any page force a logout (`<img src="…/Identity/Logout">`). Impact is availability (forced logout), not data loss.
- **Acceptance criteria:**
  - [ ] Logout is `POST` + `[ValidateAntiForgeryToken]` (or a same-site token check)
  - [ ] The `Index.cshtml` link becomes a `<form method="post">`
  - [ ] The admin `signOut()` switches to `fetch(POST)` + navigation (unblocks ADM-007)
  - [ ] Test: a cross-site `GET` no longer logs out; the `POST` flow does
- **References:** ADM-007, ADM-020
