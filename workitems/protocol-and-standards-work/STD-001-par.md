# STD-001 · [P2] Pushed Authorization Requests (PAR, RFC 9126)

**Area:** 2 · Modern Standards

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs:39–132` (all params in the query string)
- **Problem:** All authorize parameters ride the URL query string. PAR moves them into a POST to a token-issued `request_uri`, protecting them from browser history/logs/referrer leakage. Strongly recommended for public clients in OAuth 2.1 and *required* by FAPI.
- **Acceptance criteria:**
  - [ ] `POST /oauth/par` authenticates the client and returns a single-use `request_uri` with a short `expires_in`
  - [ ] The authorize endpoint accepts `request_uri` and reads the parameters from the stored PAR request
  - [ ] `request_uri` is single-use and expires; a second use → `invalid_request_uri`
  - [ ] Discovery advertises `pushed_authorization_request_endpoint` and `require_pushed_authorization_requests` (per client)
  - [ ] Tests: PAR round-trip; single-use enforcement; expiry; authorize via `request_uri`
- **References:** RFC 9126, FAPI 2.0
