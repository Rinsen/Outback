# OIDC-006 · [P1] Issue the `at_hash` claim

**Area:** 1 · OIDC Core Protocol Compliance

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:37–97,136–187`
- **Problem:** `at_hash` is not computed. It binds the ID token to the access token (left half of SHA-256 of the ASCII access token, base64url). Recommended by OIDC and expected by many RPs.
- **Acceptance criteria:**
  - [ ] When an access token is issued alongside the ID token, `at_hash` is present
  - [ ] `at_hash` = base64url(left half of SHA-256(ASCII(access_token)))
  - [ ] Absent (or omitted) when no access token is present
  - [ ] Test: recompute `at_hash` from the returned access token and assert equality
- **References:** OIDC Core §2.5 (at_hash)
