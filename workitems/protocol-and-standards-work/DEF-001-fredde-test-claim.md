# DEF-001 · [P1] Remove the `fredde_test` debug claim

**Area:** 4 · Defects

- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/UserInfoAccessor.cs:72`
- **Problem:** `result.Add("fredde_test", "120");` injects a debug claim into **every** userinfo response and into every ID token that carries user-info claims. It is test data leaking into production tokens.
- **Acceptance criteria:**
  - [ ] The line is removed
  - [ ] No other test/debug claims remain in the userinfo or ID-token paths (grep)
  - [ ] Tests: a userinfo / ID-token response contains no `fredde_test` key
- **References:** —
