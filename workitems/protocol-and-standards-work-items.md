# Outback — OAuth 2.1 / OIDC Protocol, Standards & Hardening Work Items

**Source:** Gap analysis of `E:\repos\Rinsen\Outback` against OAuth 2.1, OIDC Core, and the
modern OAuth 2.0 profile (2026-11-30).
**Scope:** `src/Outback/Rinsen.Outback` (protocol library), `src/OutbackApp/*` (identity
provider + app), `src/Admin` (admin UI).
**Status legend:** `Open` → `In Progress` → `Done`
**Priority:** P1 = High · P2 = Medium · P3 = Low

> Every item is tied to a verified file + line where applicable. Acceptance criteria are the
> definition of done. Items are ordered by priority within each area. This file is the forward
> roadmap: it complements `security-work-items.md` (remediation of the 2026-11-24 audit) and
> `admin-review-2026-11-30.md` (admin UI review) rather than duplicating them.

## Progress summary

| Area | P1 | P2 | P3 | Total |
|---|---|---|---|---|
| 1 · OIDC Core protocol compliance | 7 | 4 | 1 | 12 |
| 2 · Modern standards | 0 | 2 | 5 | 7 |
| 3 · Security hardening | 0 | 5 | 4 | 9 |
| 4 · Defects | 1 | 0 | 0 | 1 |
| **Total** | **8** | **11** | **10** | **29** |

---

## Area 1 — OIDC Core Protocol Compliance

### OIDC-001 · [P1] Implement the consent flow (currently throws)
- **Status:** Done
- **Location:** `src/Outback/Rinsen.Outback/Grants/AuthorizationCodeGrantTypeHandler.cs:132–135` · `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs:90–103`
- **Problem:** `GetCodeForExistingConsentAsync` throws `NotImplementedException`. Any client with `ConsentRequired=true` reaches this path in `OAuthController.Authorize` and gets a 500. There is no consent view for the authorization-code flow (only the device-flow consent views under `src/OutbackApp/Rinsen.Outback.App/Views/Device/`). `Client.SaveConsent` / `SavedConsentLifetime` are dead data.
- **Acceptance criteria:**
  - [x] `GetCodeForExistingConsentAsync` returns a code when a valid, unexpired saved consent exists for (client, subject, scope)
  - [x] Returns an empty code when no consent exists, so the controller renders the consent view
  - [x] A consent view (Authorize + Deny) is added for the authorization-code flow; Deny redirects with `error=access_denied`
  - [x] On Authorize, the consent is persisted (client, subject, scope, expiry = `SavedConsentLifetime`) and a code is issued
  - [x] Re-auth with an existing valid consent skips the consent screen
  - [x] Tests: first authorize shows consent; second authorize within lifetime issues a code without consent; Deny → `access_denied`; expired consent re-prompts
- **References:** OIDC Core §3.2.5 (consent), RFC 6749 §3.1
- **Implementation:** `AuthorizationCodeGrantTypeHandler.GetCodeForExistingConsentAsync` / `SaveConsentAsync`; `OAuthController.Authorize` consent branch + `POST /oauth/consent` action; `ConsentModel` + `Views/OAuth/Consent.cshtml`; consent-aware `ICodeGrantAccessor` (`GetConsentAsync` / `SaveConsentAsync`, upsert); `Client.ScopeDetails` for friendly scope names. Tests: `AuthorizationCodeConsent` (5 unit) + `OAuthConsentTests` (6 controller-level, EF InMemory).

### OIDC-002 · [P1] Implement RP-initiated logout (`end_session_endpoint`)
- **Status:** Done
- **Location:** `src/Outback/Rinsen.Outback/WellKnown/OpenIdConfiguration.cs:27–29` · `src/Outback/Rinsen.Outback/Clients/Client.cs:81` · `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs` (no action)
- **Problem:** `OpenIdConfiguration.EndSessionEndpoint` exists but is never populated, and there is no endpoint. `Client.PostLogoutRedirectUris` is stored but unused. `frontchannel_logout_supported` / `backchannel_logout_supported` are declared in the model but nothing implements them. Today the only way to end a session is the admin API.
- **Acceptance criteria:**
  - [x] `GET|POST /oauth/logout` (or `/connect/endsession`) signs the user out (cookie + `SqlTicketStore` removal) and, when `post_logout_redirect_uri` is supplied, validates it against the client's `PostLogoutRedirectUris` before redirecting
  - [x] `post_logout_redirect_uri` not in the client's list → no redirect (or `invalid_request`), never an open redirect
  - [x] Discovery advertises `end_session_endpoint` and `frontchannel_logout_supported = true`
  - [x] A `state` parameter, when supplied, is echoed back on the redirect
  - [x] Tests: logout signs out + redirects to an allowed URI; disallowed URI is not honored; `state` is echoed; discovery advertises the endpoint
- **References:** OIDC RP-Initiated Logout 1.0, OIDC Core §10
- **Implementation:** `OAuthController.Logout` (`GET|POST /oauth/logout`) ends the session via `HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme)` (removes the cookie and, with `SqlTicketStore`, the server-side ticket), then redirects only when `post_logout_redirect_uri` is an absolute http(s) URI **and** registered for an active client (`IClientService.FindClientByPostLogoutRedirectUriAsync` → `IClientAccessor`), echoing `state`; an unregistered/unsafe URI is refused (no open redirect) but the session is still ended. `LogoutModel` carries `post_logout_redirect_uri` / `state` / `id_token_hint`; POST form-body values are read when present. Discovery: `WellKnownController` sets `EndSessionEndpoint = {baseUrl}/oauth/logout` and `FrontchannelLogoutSupported = true`. Tests: `OAuthLogoutTests` (5 controller-level, EF InMemory + fake `IAuthenticationService`) + `WellKnownEndpoint.EndSessionEndpoint_IsAdvertised`.

### OIDC-003 · [P1] Support the `prompt` parameter
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs` (no `prompt`) · `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs:39–132`
- **Problem:** `AuthorizeModel` has no `prompt`. `prompt=none` is essential for silent SPA re-authentication and session detection; `prompt=login` forces re-authentication; `prompt=consent` forces the consent screen. None are available.
- **Acceptance criteria:**
  - [ ] `AuthorizeModel` accepts `prompt` (space-delimited: `none`, `login`, `consent`, `select_account`)
  - [ ] `prompt=none` with a valid existing session issues a code without any UI; with no session it returns `error=login_required` (or `consent_required` / `interaction_required` per context)
  - [ ] `prompt=login` forces re-credentials even when a session exists
  - [ ] `prompt=consent` forces the consent screen even when a saved consent exists
  - [ ] Unknown/unsupported value → `error=invalid_request`
  - [ ] Tests: each prompt value behaves as specified; `prompt=none` without a session → `login_required`
- **References:** OIDC Core §3.1.2.1

### OIDC-004 · [P1] Support `max_age` and issue `auth_time`
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs` (no `max_age`) · `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:136–187` (no `auth_time`) · `src/Outback/Rinsen.Outback/Claims/StandardClaims.cs:50` (defined, unused)
- **Problem:** No `max_age` parameter and no `auth_time` claim. `auth_time` is REQUIRED by OIDC when `max_age` is requested; it is also expected by many RPs. The login flow already knows when authentication occurred (`PrivateLogin`), but it is never recorded.
- **Acceptance criteria:**
  - [ ] `AuthorizeModel` accepts `max_age` (integer seconds)
  - [ ] When `max_age` is supplied and the last authentication is older than `max_age`, force re-authentication; otherwise reuse the session
  - [ ] The ID token includes `auth_time` (Unix seconds) reflecting the time of the last end-user authentication
  - [ ] `auth_time` is captured at `LoginService.PrivateLogin` and carried through to the code grant / ID token
  - [ ] Tests: fresh session honors `max_age`; stale session re-prompts; `auth_time` present and correct
- **References:** OIDC Core §3.1.3.4, §2.5 (auth_time)

### OIDC-005 · [P1] Issue the `amr` claim (authentication methods)
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:136–187` · `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs:160–207` · `src/Outback/Rinsen.Outback/Claims/StandardClaims.cs:251` (defined, unused)
- **Problem:** The ID token never carries `amr`. The system already distinguishes password-only login from TOTP login (`ConfirmTotpCode` vs `LoginAsync`), but that fact is lost — a token cannot prove 2FA was used. This is the highest-value claim gap given TOTP is implemented.
- **Acceptance criteria:**
  - [ ] Login records the method(s) used (e.g. `pwd`, `otp`) on the session/principal
  - [ ] The ID token includes `amr` as a JSON array (e.g. `["pwd","otp"]`)
  - [ ] A password-only login yields `amr=["pwd"]`; a TOTP login yields `amr=["pwd","otp"]`
  - [ ] Tests: assert `amr` content for both paths
- **References:** OIDC Core §2.5 (amr), IANA OAuth Authentication Method References

### OIDC-006 · [P1] Issue the `at_hash` claim
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:37–97,136–187`
- **Problem:** `at_hash` is not computed. It binds the ID token to the access token (left half of SHA-256 of the ASCII access token, base64url). Recommended by OIDC and expected by many RPs.
- **Acceptance criteria:**
  - [ ] When an access token is issued alongside the ID token, `at_hash` is present
  - [ ] `at_hash` = base64url(left half of SHA-256(ASCII(access_token)))
  - [ ] Absent (or omitted) when no access token is present
  - [ ] Test: recompute `at_hash` from the returned access token and assert equality
- **References:** OIDC Core §2.5 (at_hash)

### OIDC-007 · [P1] Issue the `sid` claim
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:136–187` · `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs:249–274` (session id generated for the cookie, not the token)
- **Problem:** `LoginService` generates a `sessionId` for the cookie principal, but the ID token has no `sid`. `sid` is the standard session identifier used for session management and is REQUIRED for back-channel logout (OIDC-011).
- **Acceptance criteria:**
  - [ ] The ID token includes `sid` (a unique, opaque session identifier)
  - [ ] `sid` is stable across the session (refresh of the ID token keeps the same `sid`)
  - [ ] `sid` is high-entropy and not guessable
  - [ ] Tests: `sid` present; same `sid` across a refresh; different `sid` for a new session
- **References:** OIDC Core §2.5 (sid), OIDC Session Management 1.0

### OIDC-008 · [P2] Support `acr_values`
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs` (no `acr_values`) · `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs`
- **Problem:** No ACR concept. Even with TOTP available, a client cannot request "authentication at level 2FA". `acr_values` on the request and `acr` in the ID token are the standard mechanism.
- **Acceptance criteria:**
  - [ ] `AuthorizeModel` accepts `acr_values` (space-delimited)
  - [ ] Define ACR levels (e.g. `0`=password, `1`=password+2FA); map to the login flow
  - [ ] When the requested ACR cannot be met, return `error=interaction_required` (or force the stronger flow)
  - [ ] The ID token includes `acr` reflecting the achieved level
  - [ ] Tests: requesting a higher ACR forces 2FA; unmet ACR → correct error
- **References:** OIDC Core §3.1.2.1, §2.5 (acr)

### OIDC-009 · [P2] Support the `claims` parameter
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs` (no `claims`) · `src/OutbackApp/Rinsen.IdentityProvider/Outback/UserInfoAccessor.cs:24–75`
- **Problem:** No way to request specific or essential claims. `UserInfoAccessor` returns a fixed set based on scope; there is no `claims` request parameter (JSON or URI) and no `essential` handling.
- **Acceptance criteria:**
  - [ ] `AuthorizeModel` accepts `claims` (JSON object or URI)
  - [ ] Requested optional claims are included in the ID token; `essential:true` claims that cannot be satisfied → `error=invalid_request` (or omitted per policy, documented)
  - [ ] Claims are still gated by the granted scopes
  - [ ] Tests: requested claim present; essential-but-unavailable → correct behavior
- **References:** OIDC Core §5.5

### OIDC-010 · [P2] Implement the token revocation endpoint (RFC 7009)
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs` (no action) · `src/Outback/Rinsen.Outback/Accessors/` (no revocation accessor)
- **Problem:** No `/oauth/revoke`. A client cannot revoke its own refresh token (or access token); only the admin API can. RFC 7009 is a standard, expected endpoint.
- **Acceptance criteria:**
  - [ ] `POST /oauth/revoke` accepts `token` + `token_type_hint` and authenticates the client
  - [ ] Revoking a refresh token marks the grant (and, per policy, its family) as resolved so it can no longer be used
  - [ ] Revoking an unknown/already-revoked token returns `200` (RFC 7009 §2.1)
  - [ ] Discovery advertises `revocation_endpoint` and `revocation_endpoint_auth_methods_supported`
  - [ ] Tests: revoke → subsequent refresh fails; double-revoke → 200; wrong client → 400/401
- **References:** RFC 7009, RFC 8414 §5 (metadata)

### OIDC-011 · [P2] Implement back-channel logout
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/WellKnown/OpenIdConfiguration.cs:37–41` (declared, unimplemented) · `src/OutbackApp/Rinsen.IdentityProvider/UserActivityService.cs` (session revocation exists, no notification)
- **Problem:** `backchannel_logout_supported` is declared in the model but nothing implements it. There is no mechanism to notify RPs when a session ends (password change, admin revocation, logout).
- **Acceptance criteria:**
  - [ ] On session end, POST a signed `logout_token` (JWT) to each client's `backchannel_logout_uri`
  - [ ] `logout_token` carries `sid`, `sub`, `iss`, `aud`, `events={"http://schemas.openid.net/event/backchannel-logout"}`
  - [ ] Clients must be configured with a `backchannel_logout_uri`; delivery failures are logged and retried per policy
  - [ ] Discovery advertises `backchannel_logout_supported` and `backchannel_logout_session_supported`
  - [ ] Tests: session end triggers a correctly-signed `logout_token` to the registered URI
- **References:** OIDC Back-Channel Logout 1.0

### OIDC-012 · [P3] Populate `session_state`
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs:115–122` (hardcoded `SessionState = null`)
- **Problem:** The `form_post` response sets `SessionState = null`. OIDC Session Management expects a `session_state` value so RPs can detect session changes across tabs.
- **Acceptance criteria:**
  - [ ] `session_state` is a non-empty, per-session value derived from `sid`/session
  - [ ] Present in both the redirect and `form_post` responses
  - [ ] Test: `session_state` is non-empty and stable for the session
- **References:** OIDC Session Management 1.0

---

## Area 2 — Modern Standards

### STD-001 · [P2] Pushed Authorization Requests (PAR, RFC 9126)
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

### STD-002 · [P3] DPoP (RFC 9449)
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs` · `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs`
- **Problem:** No Demonstrable Proof of Possession. DPoP binds the access token to a client-held key, mitigating token-theft/replay for public clients. It is the modern token-binding standard.
- **Acceptance criteria:**
  - [ ] Clients may present a `DPoP` proof (JWT) at the token endpoint; the AS binds the token to the `cnf` (DPoP key) claim
  - [ ] Resource requests must present a matching `DPoP` proof; mismatch → `400 invalid_dpop_proof`
  - [ ] DPoP key rotation via `dpop_jkt` is supported
  - [ ] Discovery advertises `dpop_signing_alg_values_supported`
  - [ ] Tests: valid proof accepted; tampered/replayed proof rejected; key rotation works
- **References:** RFC 9449

### STD-003 · [P2] `private_key_jwt` client authentication (RFC 7523)
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/Clients/ClientIdentityHelper.cs` (only `client_secret_basic`/`post`) · `src/Outback/Rinsen.Outback/Controllers/WellKnownController.cs:61–69`
- **Problem:** Only `client_secret_basic` and `client_secret_post` are supported. Asymmetric client authentication (`private_key_jwt`) is the modern norm and removes the shared-secret from the client entirely.
- **Acceptance criteria:**
  - [ ] A client may authenticate with a signed JWT (`client_assertion_type=urn:ietf:params:oauth:client-assertion-type:jwt-bearer`)
  - [ ] The JWT is validated (signature against the client's registered key, `iss`/`sub`=client_id, `aud`=token endpoint, `exp`, `jti` replay check)
  - [ ] Discovery advertises `token_endpoint_auth_methods_supported` including `private_key_jwt`
  - [ ] Tests: valid assertion accepted; wrong signature / expired / replayed `jti` rejected
- **References:** RFC 7523, RFC 7521

### STD-004 · [P3] CIBA (RFC 9126)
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

### STD-005 · [P3] Resource Indicators (RFC 8707)
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:259–264` (audience derived from scope) · `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs`
- **Problem:** Audience is derived from the granted scopes. `resource` is the standard way for a client to request an access token for a specific resource server, especially with multi-audience tokens.
- **Acceptance criteria:**
  - [ ] `AuthorizeModel` and `TokenModel` accept `resource`
  - [ ] The requested resource(s) are validated against the client's allowed resources; the access token's `aud` reflects them
  - [ ] Unknown resource → `invalid_target`
  - [ ] Tests: valid resource in `aud`; disallowed resource → `invalid_target`
- **References:** RFC 8707

### STD-006 · [P3] Request objects / JARM (JAR)
- **Status:** Open
- **Location:** `src/Outback/Rinsen.Outback/WellKnown/OpenIdConfiguration.cs:67–68` (`request_parameter_supported` never set) · `src/Outback/Rinsen.Outback/Models/AuthorizeModel.cs`
- **Problem:** `request_parameter_supported` is in the discovery model but never set `true`. No support for `request` (signed JWT) or `request_uri` (JAR) to carry authorize parameters in a signed, tamper-evident object.
- **Acceptance criteria:**
  - [ ] Authorize accepts `request` (JWT) and/or `request_uri`; parameters are read from the validated object
  - [ ] `request` JWT is validated (signature, `iss`/`aud`, `exp`, `jti`); `request_uri` is fetched over TLS and single-use
  - [ ] Discovery sets `request_parameter_supported` / `request_uri_parameter_supported` accurately
  - [ ] Tests: signed `request` accepted; tampered/replayed rejected
- **References:** OpenID JAR, RFC 7517/7519

### STD-007 · [P3] WebAuthn / FIDO2 passkeys
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/LocalAccounts/LocalAccount.cs` (TOTP only) · `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs`
- **Problem:** The only MFA is TOTP. WebAuthn/passkeys are the direction of travel for phishing-resistant authentication and are now expected in a modern IdP.
- **Acceptance criteria:**
  - [ ] A user can register a passkey (WebAuthn `create`) bound to their account
  - [ ] Login/2FA accepts a WebAuthn `assertion` as a valid `amr` method (`["webauthn"]`)
  - [ ] Credential public keys stored (encrypted at rest, consistent with the TOTP-secret boundary)
  - [ ] `amr` reflects the WebAuthn method (see OIDC-005)
  - [ ] Tests: register → authenticate round-trip; replayed assertion rejected; `amr` includes `webauthn`
- **References:** W3C WebAuthn Level 2, FIDO2

---

## Area 3 — Security Hardening

### HARD-001 · [P2] Send security headers (CSP, HSTS, framing, referrer)
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/Program.cs` (no header middleware) · `src/OutbackApp/Rinsen.Outback.App/Startup.cs` · `src/Admin` (CSP-ready per ADM-021)
- **Problem:** No `Content-Security-Policy`, `frame-ancestors`/`X-Frame-Options`, `Referrer-Policy`, `X-Content-Type-Options`, or **HSTS** is sent anywhere. The admin app is already CSP-ready (ADM-005/ADM-021) but the headers are never emitted.
- **Acceptance criteria:**
  - [ ] A header middleware (or LB config) sets: `Content-Security-Policy` (the ADM-021 policy), `Referrer-Policy: strict-origin-when-cross-origin`, `X-Content-Type-Options: nosniff`, `frame-ancestors 'none'`
  - [ ] `app.UseHsts()` is enabled for non-development
  - [ ] `Set-Cookie` for the session cookie is `Secure` in production
  - [ ] Tests / manual: headers present on HTML and API responses; HSTS present over HTTPS
- **References:** OWASP Secure Headers Project, ADM-021

### HARD-002 · [P2] Antiforgery on the admin API mutating endpoints
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/ApiControllers/UserController.cs` · `ClientController.cs` · `ScopeController.cs` · `AdminController.cs` (no antiforgery)
- **Problem:** All mutating admin endpoints rely solely on `SameSite=Lax`. `SameSite` is a browser heuristic, not a robust CSRF control (it does not stop same-site attacks). The Identity forms already use `[ValidateAntiForgeryToken]`; the API does not.
- **Acceptance criteria:**
  - [ ] `[AutoValidateAntiforgeryToken]` (or `[ValidateAntiForgeryToken]`) on all `POST/PUT/DELETE` admin endpoints
  - [ ] The admin UI obtains and sends the antiforgery token (cookie + header) on mutating calls
  - [ ] A cross-site forged mutation is rejected (400)
  - [ ] Tests: request without a valid token → 400; with token → succeeds
- **References:** ASP.NET Core Antiforgery, ADM-019

### HARD-003 · [P3] Fix logout CSRF (state-changing GET)
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/Controllers/IdentityController.cs:317–321` · `src/OutbackApp/Rinsen.Outback.App/Views/Identity/Index.cshtml:35` · `src/Admin/js/layout.js:37–39`
- **Problem:** `GET /Identity/Logout` with no antiforgery token lets any page force a logout (`<img src="…/Identity/Logout">`). Impact is availability (forced logout), not data loss.
- **Acceptance criteria:**
  - [ ] Logout is `POST` + `[ValidateAntiForgeryToken]` (or a same-site token check)
  - [ ] The `Index.cshtml` link becomes a `<form method="post">`
  - [ ] The admin `signOut()` switches to `fetch(POST)` + navigation (unblocks ADM-007)
  - [ ] Test: a cross-site `GET` no longer logs out; the `POST` flow does
- **References:** ADM-007, ADM-020

### HARD-004 · [P2] Rate-limit the admin API mutating endpoints
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/ApiControllers/UserController.cs:80–118` (no `[EnableRateLimiting]`) · `src/Outback/Rinsen.Outback/RateLimiting.cs`
- **Problem:** The anonymous credential endpoints are throttled (SEC-016), but the admin API (password reset, TOTP enable/disable, revoke-all) has no throttle. It is an authenticated-abuse surface.
- **Acceptance criteria:**
  - [ ] A dedicated admin rate-limit policy (or reuse of `credentials`) is applied to the mutating admin endpoints, at minimum `POST {id}/Password` and `POST {id}/Totp/Enable|Disable`
  - [ ] 429 is returned when the window is exceeded; limits are configurable
  - [ ] The per-IP partitioner is correct behind the load balancer (`X-Forwarded-For` already trusted in-container)
  - [ ] Test: N+1th mutating call in the window → 429
- **References:** SEC-016, ADM-025

### HARD-005 · [P2] Audit-log admin TOTP enable/disable and password resets
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/ApiControllers/UserController.cs:94–118` · `src/OutbackApp/Rinsen.IdentityProvider/UserService.cs:182–211` (no `AuditLog`) · `src/OutbackApp/Rinsen.IdentityProvider/AuditLogging/AuditLog.cs`
- **Problem:** The self-service path logs `TotpEnabled`; the admin path (enable/disable, re-fetch secret, password reset) leaves no audit trail. An admin changing a user's 2FA is currently untraceable.
- **Acceptance criteria:**
  - [ ] Admin TOTP enable/disable/rotate and password reset emit `AuditLog` events
  - [ ] Events record the acting admin's identity (add an actor column or embed it in `Details`)
  - [ ] The Base32 TOTP secret value never reaches a log
  - [ ] Tests: each admin action produces an audit row with the actor; no secret in the log
- **References:** ADM-024, ADM-025

### HARD-006 · [P2] Signing-key rotation
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/TokenSigningAccessor.cs` · `src/Outback/Rinsen.Outback/Models/EllipticCurveJsonWebKeyModel.cs` (single `kid`) · `src/Outback/Rinsen.Outback/Controllers/WellKnownController.cs:119–128`
- **Problem:** A single ES256 key is used with no rotation story. JWKS serves one `kid`; there is no mechanism to rotate the signing key without invalidating every RP's cached key.
- **Acceptance criteria:**
  - [ ] Support multiple signing keys; JWKS returns all active public keys with distinct `kid`s
  - [ ] A rotation flow: add new key → sign with new key → keep old key for verification → retire old key
  - [ ] Tokens carry a `kid` in the JWT header matching the JWKS entry
  - [ ] RPs can validate across the overlap window
  - [ ] Tests: two keys in JWKS; a token signed with the new key validates; retired key is rejected
- **References:** RFC 7517 (JWKS), RFC 7515 (JWS header `kid`)

### HARD-007 · [P3] Password strength / breach policy
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/LocalAccounts/LocalAccountService.cs:45–75` (create) · `src/OutbackApp/Rinsen.IdentityProvider/UserService.cs` (reset)
- **Problem:** No strength or breach check on password creation or reset. Weak or previously-breached passwords are accepted.
- **Acceptance criteria:**
  - [ ] A strength policy (e.g. zxcvbn or length + complexity) is enforced on create and reset
  - [ ] Optional breach check via HIBP k-anonymity (offline-friendly, no full hash sent)
  - [ ] Weak/breached passwords are rejected with a clear, non-enumerating message
  - [ ] Tests: weak password rejected; strong accepted; breach policy honored
- **References:** OWASP Password Storage Cheat Sheet

### HARD-008 · [P3] Self-service password reset
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.Outback.App/Controllers/IdentityController.cs` (admin reset only) · `src/OutbackApp/Rinsen.IdentityProvider/UserService.cs`
- **Problem:** There is no self-service password reset; only an admin can change a password. A real IdP needs a user-driven reset flow.
- **Acceptance criteria:**
  - [ ] A reset flow (email link or code) that is single-use, short-lived, and rate-limited
  - [ ] The reset token is high-entropy, stored hashed, and bound to the account
  - [ ] On success, the password is re-hashed (current KDF) and active sessions/refresh tokens are optionally revoked
  - [ ] Enumerating attacks are prevented (uniform response for unknown accounts)
  - [ ] Tests: valid reset works; expired/replayed token rejected; unknown account indistinguishable
- **References:** OWASP Authentication Cheat Sheet

### HARD-009 · [P3] Email confirmation flow
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/UserInfoAccessor.cs:56–58` (`EmailConfirmed` stored, never set) · `src/OutbackApp/Rinsen.IdentityProvider/Identity.cs`
- **Problem:** `EmailConfirmed` is stored and surfaced as `email_verified`, but there is no flow to actually confirm an address, so it is always false.
- **Acceptance criteria:**
  - [ ] A confirmation flow (single-use, short-lived token) sets `EmailConfirmed = true`
  - [ ] `email_verified` in the ID token / userinfo reflects the real state
  - [ ] Re-confirmation on email change re-opens the unconfirmed state
  - [ ] Tests: confirm → `email_verified=true`; unconfirmed account → `false`
- **References:** OIDC Core §2 (email, email_verified)

---

## Area 4 — Defects

### DEF-001 · [P1] Remove the `fredde_test` debug claim
- **Status:** Open
- **Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/UserInfoAccessor.cs:72`
- **Problem:** `result.Add("fredde_test", "120");` injects a debug claim into **every** userinfo response and into every ID token that carries user-info claims. It is test data leaking into production tokens.
- **Acceptance criteria:**
  - [ ] The line is removed
  - [ ] No other test/debug claims remain in the userinfo or ID-token paths (grep)
  - [ ] Tests: a userinfo / ID-token response contains no `fredde_test` key
- **References:** —

---

## Suggested sequencing

1. **P1 batch (correctness/protocol):** OIDC-001 (consent), OIDC-002 (end_session), OIDC-003 (prompt), OIDC-004 (max_age/auth_time), OIDC-005 (amr), OIDC-006 (at_hash), OIDC-007 (sid), DEF-001 (fredde_test). This unblocks real clients and fixes the two things that 500 today.
2. **P2 batch (usefulness + hardening):** OIDC-008/009/010/011, STD-001 (PAR), STD-003 (private_key_jwt), HARD-001/002/004/005/006.
3. **P3 batch (differentiation/maturity):** OIDC-012, STD-002/004/005/006/007, HARD-003/007/008/009.

> *Generated 2026-11-30 from a protocol/standards/security gap analysis. No source modifications made.*
