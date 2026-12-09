# DEF-001 · [P1] Remove the `fredde_test` debug claim

**Area:** 4 · Defects

- **Status:** Done
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/UserInfoAccessor.cs:72`
- **Problem:** `result.Add("fredde_test", "120");` injects a debug claim into **every** userinfo response and into every ID token that carries user-info claims. It is test data leaking into production tokens.
- **Acceptance criteria:**
  - [x] The line is removed
  - [x] No other test/debug claims remain in the userinfo or ID-token paths (grep)
  - [x] Tests: a userinfo / ID-token response contains no `fredde_test` key
- **References:** —
- **Implementation:** The `result.Add("fredde_test", "120");` line was removed from `UserInfoAccessor.GetUserInfoClaims` (commit `4000827`, OIDC-001 consent-flow work). A grep of the userinfo and ID-token paths confirms no other test/debug claims remain. Regression test added: `UserInfoAccessorTests` (2 tests) exercises the real `UserInfoAccessor` against an EF InMemory scope with standard user-info claims and asserts the expected claims are present, `fredde_test` is absent, and no unexpected non-standard claim keys leak through.
