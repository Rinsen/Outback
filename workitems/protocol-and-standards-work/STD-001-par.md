# STD-001 · [P2] Pushed Authorization Requests (PAR, RFC 9126)

**Area:** 2 · Modern Standards

- **Status:** Done (2026-12-06)
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs` (PAR endpoint + authorize `request_uri` handling)
- **Problem:** All authorize parameters ride the URL query string. PAR moves them into a POST to a token-issued `request_uri`, protecting them from browser history/logs/referrer leakage. Strongly recommended for public clients in OAuth 2.1 and *required* by FAPI.
- **Acceptance criteria:**
  - [x] `POST /oauth/par` authenticates the client and returns a single-use `request_uri` with a short `expires_in`
  - [x] The authorize endpoint accepts `request_uri` and reads the parameters from the stored PAR request
  - [x] `request_uri` is single-use and expires; a second use → `invalid_request_uri`
  - [x] Discovery advertises `pushed_authorization_request_endpoint` and `require_pushed_authorization_requests` (per client)
  - [x] Tests: PAR round-trip; single-use enforcement; expiry; authorize via `request_uri`
- **Resolution:** New `POST /oauth/par` endpoint (rate-limited, client-authenticated via basic or post credentials, validates `response_type=code` + PKCE + scope + redirect_uri) returns a single-use `request_uri` (`urn:ietf:params:oauth:request_uri:{guid}`, 60 s lifetime) backed by `IPushedAuthorizationRequestStore` (in-memory default; EF Core store in `Rinsen.IdentityProvider` with atomic `ExecuteUpdateAsync` consume). The authorize endpoint consumes the PAR request (single-use, expiry-checked, cross-client mismatch → `invalid_request_uri`) and uses the stored parameters; `AuthorizeModel`'s `[Required]` attributes were removed in favor of explicit validation because `[ApiController]` automatic model-state validation would reject the PAR path before the action could distinguish the two modes. Per-client `RequirePushedAuthorizationRequests` flag (entity + `Client` + admin API/UI + backup export) enforces PAR at the authorize endpoint. Discovery advertises `pushed_authorization_request_endpoint` and `require_pushed_authorization_requests` (false — no global requirement). DB version 4 adds the `OutbackPushedAuthorizationRequests` table and the client flag column. Covered by `tests/Rinsen.Outback.Tests/PushedAuthorizationRequestTests.cs` (17 tests: response shape, client auth, parameter validation, full round-trip incl. token exchange, single-use, unknown/cross-client `request_uri`, per-client enforcement, store unit tests incl. expiry) plus a discovery test in `WellKnownEndpoint.cs`; full suite green (234 tests, 0 failures).
- **References:** RFC 9126, FAPI 2.0
