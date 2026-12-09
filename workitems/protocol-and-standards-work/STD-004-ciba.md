# STD-004 · [P3] CIBA (RFC 9126)

**Area:** 2 · Modern Standards

- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs` (no CIBA endpoints)
- **Problem:** No Client-Initiated Backchannel Authentication. CIBA enables push/poll login (QR, out-of-band) with higher-assurance flows and decouples authentication from the browser.
- **Acceptance criteria:**
  - [ ] `POST /oauth/ciba` issues an `auth_req_id` and supports `qrcode` mode
  - [ ] Backchannel `authn_request` to the client's `ciba_authn_request_uri` (signed) or poll/notify
  - [ ] `auth_req_id` is single-use and expires; token endpoint accepts it via `grant_type=urn:ietf:params:oauth:grant-type:ciba`
  - [ ] Discovery advertises the CIBA endpoints and modes
  - [ ] Tests: full CIBA flow (request → backchannel → token); single-use/expiry
- **References:** RFC 9126
