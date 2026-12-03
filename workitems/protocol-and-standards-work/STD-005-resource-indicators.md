# STD-005 · [P3] Resource Indicators (RFC 8707)

**Area:** 2 · Modern Standards

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:259–264` (audience derived from scope) · `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs`
- **Problem:** Audience is derived from the granted scopes. `resource` is the standard way for a client to request an access token for a specific resource server, especially with multi-audience tokens.
- **Acceptance criteria:**
  - [ ] `AuthorizeModel` and `TokenModel` accept `resource`
  - [ ] The requested resource(s) are validated against the client's allowed resources; the access token's `aud` reflects them
  - [ ] Unknown resource → `invalid_target`
  - [ ] Tests: valid resource in `aud`; disallowed resource → `invalid_target`
- **References:** RFC 8707
