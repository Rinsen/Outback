# Outback OIDC Work Items — Code Review (Maintenance & Security)

**Date:** 2026-12-06
**Scope:** OIDC-001 through OIDC-012 (Area 1 — OIDC Core Protocol Compliance) + the constructor-injection refactor for `OAuthController`
**Branch:** `oidc-core-protocol`
**Commits reviewed:** `4000827` … `adf523f` (12 commits, 107 files, ~9,959 insertions)
**Reviewed by:** AI assistant

---

## Executive Summary

The OIDC Area 1 work is a high-quality, well-tested implementation of the core protocol
features (consent, RP-initiated logout, `prompt`, `max_age`/`auth_time`, `amr`, `at_hash`,
`sid`, `acr_values`, `claims`, token revocation, back-channel logout, and `session_state`).
The code is well-organized, well-documented, and follows the existing codebase patterns.
The security-critical paths (PKCE, client authentication, secret hashing, redirect-URI
validation, and token signing) are handled correctly.

This review identifies **3 high-severity** findings, **3 medium-severity** findings, and
**2 low-severity** findings, plus **7 maintenance** findings. The most important issues are:

1. **Logout CSRF** — the `end_session_endpoint` is a state-changing GET with no
   anti-forgery protection (already tracked as HARD-003).
2. **Back-channel logout SSRF surface** — the server makes outbound HTTP requests to
   client-configured URIs with no scheme/host allow-list.
3. **Back-channel logout issuer resolution** — the `iss` claim can be an empty string
   when no HTTP context is available, which would produce an invalid logout token.

The maintenance findings are mostly about code organization (a large controller, some
duplication, and a few hardcoded constants) and are lower priority. A separate section
documents the security-critical paths that were **verified correct** and require no action.

---

## Scope of the Review

### Files reviewed (production code)

| Area | Files |
|---|---|
| Protocol library (`Rinsen.Outback`) | `OAuthController.cs`, `WellKnownController.cs`, `AuthorizationCodeGrantTypeHandler.cs`, `TokenService.cs`, `AcrValues.cs`, `ClaimsRequest.cs`, `SessionState.cs`, `IBackchannelLogoutNotifier.cs`, `NoOpBackchannelLogoutNotifier.cs`, `ConsentModel.cs`, `LogoutModel.cs`, `RevokeModel.cs`, `AuthorizeModel.cs`, `ErrorResponse.cs`, `EssentialClaimNotSatisfiedException.cs`, `AuthorizationCodeGrant.cs`, `RefreshTokenGrantTypeHandler.cs`, `Client.cs`, `ClientService.cs`, `ClientValidator.cs`, `ClientIdentityHelper.cs`, `StandardClaims.cs`, `OpenIdConfiguration.cs`, `IGrantAccessor.cs`, `IClientAccessor.cs`, `IClientService.cs`, `ExtensionMethods.cs`, `RateLimiting.cs`, `HashHelper.cs`, `SecretComparer.cs`, `RandomStringGenerator.cs`, `Authorize.cshtml` (form_post view) |
| Identity provider (`Rinsen.IdentityProvider`) | `BackchannelLogoutNotifier.cs`, `LoginService.cs`, `UserActivityService.cs`, `GrantAccessor.cs`, `ClientAccessor.cs`, `ClientService.cs`, `UserInfoAccessor.cs`, `TokenSigningAccessor.cs`, `OutbackDbContext.cs`, `OutbackClient.cs`, `OutbackCodeGrant.cs`, `OutbackRefreshTokenGrant.cs`, `OutbackClientBackchannelLogoutUri.cs`, `BackupGenerator.cs`, `BackupClient.cs`, `BackupClientBackchannelLogoutUri.cs`, `ExtensionMethods.cs`, `OutbackTableInstallation.cs` |
| App (`Rinsen.Outback.App`) | `Consent.cshtml` |

### Files reviewed (test code)

| Project | Files |
|---|---|
| `Rinsen.Outback.Tests` | `OAuthLogoutTests.cs`, `OAuthConsentTests.cs`, `OAuthPromptTests.cs`, `OAuthMaxAgeTests.cs`, `OAuthAcrTests.cs`, `OAuthClaimsTests.cs`, `OAuthRevokeTests.cs`, `OAuthSessionStateTests.cs`, `OAuthSidTests.cs`, `TokenAtHashTests.cs`, `TokenAmrTests.cs`, `TokenAcrTests.cs`, `TokenAuthTimeTests.cs`, `TokenClaimsTests.cs`, `TokenSidTests.cs`, `WellKnownEndpoint.cs`, `AuthorizationCodeConsent.cs`, `AuthorizationCodeGrant.cs` |
| `Rinsen.IdentityProvider.Tests` | `BackchannelLogoutNotifierTests.cs`, `LoginAcrTests.cs`, `LoginAmrTests.cs`, `LoginAuthTimeTests.cs`, `LoginSidTests.cs`, `LogoutTests.cs`, `UserActivityServiceTests.cs`, `GrantAccessorTests.cs` |

---

## Security Findings

### High Severity

#### S1 — Logout CSRF: state-changing GET with no anti-forgery protection

**Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs:401-461`
**Work item:** OIDC-002 (RP-initiated logout)
**Related work item:** HARD-003 (already tracked, Open)

The `end_session_endpoint` (`/oauth/logout`) is exposed as both `GET` and `POST` and is
not protected by an anti-forgery token:

```csharp
[HttpGet]
[HttpPost]
[Route("logout")]
public async Task<IActionResult> Logout([FromQuery] LogoutModel model)
```

Because the endpoint is a state-changing `GET` that is accessible without authentication,
a malicious web page can force a logged-in user to log out by issuing a GET request
(e.g. via an `<img>` tag, a `fetch()` call, or a redirect). This is a classic logout-CSRF
vulnerability.

The impact is amplified by OIDC-011: the logout endpoint now triggers back-channel logout
notifications to every client with a registered `backchannel_logout_uri`. An attacker who
can repeatedly force a user to log out can also repeatedly trigger outbound POSTs to the
Relying Parties' back-channel logout endpoints (a mild DoS vector against the RPs).

**Mitigations already in place:**
- The `post_logout_redirect_uri` is only honored when it is registered for a client and is
  an absolute `http(s)` URI (`IsSafePostLogoutRedirectUri`), so the endpoint cannot be
  abused as an open redirect.
- The `state` parameter is echoed back unchanged.

**Recommendation:**
- Restrict the state-changing behavior to `POST` only, or require an anti-forgery token
  (or a custom header / `Sec-Fetch-SameSite` check) for the session-ending action.
- Keep the `GET` variant for protocol compatibility (some RPs issue a GET to the
  `end_session_endpoint`), but consider gating the session-end + back-channel-logout
  notification behind the `POST` variant or a same-site check.
- This is already tracked as HARD-003; the back-channel logout work (OIDC-011) raises its
  priority.

---

#### S2 — Back-channel logout: outbound HTTP to client-configured URIs (SSRF surface)

**Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/BackchannelLogoutNotifier.cs:164-194`
**Work item:** OIDC-011 (back-channel logout)

The `BackchannelLogoutNotifier` makes outbound `POST` requests to each client's registered
`backchannel_logout_uri`:

```csharp
using var response = await httpClient.PostAsync(uri, form, cancellationToken);
```

There is no validation of the URI's scheme or host. The URI is stored in the
`OutbackClientBackchannelLogoutUri` table and can be set via the admin API
(`ClientService.UpdateBackchannelLogoutUris`). If an attacker gains access to the admin
API (or a client admin is compromised), they could register a `backchannel_logout_uri`
that points at an internal service (e.g. `http://169.254.169.254/latest/meta-data/` for
cloud metadata, or an internal admin panel) and trigger the server to make a request to it
whenever a user logs out. This is a Server-Side Request Forgery (SSRF) vector.

**Mitigations already in place:**
- The `backchannel_logout_uri` can only be set by an authenticated admin via the admin
  API, which is a trusted role.
- The request is a `POST` with a fixed form body (`logout_token=<JWT>`), so the attacker
  cannot control the request body.
- The response is not returned to the caller (only logged), so the attacker cannot read
  the response body directly.

**Recommendation:**
- Validate the `backchannel_logout_uri` at registration time (require `https` in
  production, reject private/link-local/IP-literal hosts, or maintain an allow-list of
  permitted hosts).
- Consider using a dedicated `HttpClient` with a restricted proxy or DNS resolution to
  prevent SSRF.
- Document the SSRF risk in the admin UI when a client admin configures a
  `backchannel_logout_uri`.

**Status: Fixed (2026-12-06).** A shared validator
(`src/Outback/Rinsen.Outback/BackchannelLogoutUriValidator.cs`) now enforces, at
registration time and again at send time:
- the value is an absolute URI with a host;
- the scheme is `http` or `https`;
- link-local IP-literal hosts (IPv4 `169.254.0.0/16`, IPv6 `fe80::/10` — the cloud
  metadata / API endpoints) are rejected.

Registration-time validation is wired into
`ClientService.UpdateBackchannelLogoutUris` (throws `ArgumentException`, mapped to a
`400 { detail }` response by the new `ClientExceptionFilter` on `ClientController`).
The notifier re-validates each URI immediately before the outbound POST (defense in
depth for rows registered before the check existed). Loopback and private (RFC 1918)
hosts are intentionally allowed for self-hosted deployments; a stricter SSRF posture
should be enforced at the network layer (restricted proxy / egress policy). Covered by
`BackchannelLogoutUriValidatorTests` and
`BackchannelLogoutNotifierTests.NotifySessionEndedAsync_LinkLocalBackchannelLogoutUri_SkipsUri`.

---

#### S3 — Back-channel logout: `iss` claim can be an empty string

**Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/BackchannelLogoutNotifier.cs:196-211`
**Work item:** OIDC-011 (back-channel logout)

The `ResolveIssuer()` method returns `string.Empty` when neither the `Issuer` property nor
an HTTP context is available:

```csharp
private string ResolveIssuer()
{
    if (!string.IsNullOrEmpty(Issuer))
    {
        return Issuer;
    }

    var httpContext = _httpContextAccessor?.HttpContext;

    if (httpContext is not null)
    {
        return httpContext.Request.Scheme + "://" + httpContext.Request.Host.ToString();
    }

    return string.Empty;  // <-- empty issuer
}
```

If the notifier is invoked in a context where there is no HTTP request (e.g. a background
job, a message-queue consumer, or a test that does not set up an `IHttpContextAccessor`),
the `iss` claim of the logout token will be an empty string. A Relying Party that validates
the `iss` claim (as it should) will reject the token, and the back-channel logout will
silently fail.

**Recommendation:**
- Throw a descriptive exception (or log a warning and skip the notification) when the
  issuer cannot be resolved, rather than emitting a token with an empty `iss`.
- Alternatively, require the `Issuer` to be set explicitly when the notifier is used
  outside an HTTP request context.

**Status: Fixed (2026-12-06).** `ResolveIssuer()` now returns `string?` (null when the
issuer cannot be resolved from either the `Issuer` property or the HTTP context).
`NotifySessionEndedAsync` fails closed: it logs a warning and skips the notification
rather than emitting a token with an empty `iss` claim. Covered by
`BackchannelLogoutNotifierTests.NotifySessionEndedAsync_NoIssuer_NoHttpContext_SendsNothing`.

---

### Medium Severity

#### S4 — Token revocation revokes the entire token family

**Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/GrantAccessor.cs:167-205`
**Work item:** OIDC-010 (token revocation)

When a client revokes a refresh token via the `/oauth/revoke` endpoint, the implementation
revokes the entire token family (all refresh tokens derived from the same authorization
code), not just the single token:

```csharp
if (outbackRefreshTokenGrant.FamilyId != Guid.Empty)
{
    var familyGrants = await _outbackDbContext.RefreshTokenGrants
        .Where(m => m.FamilyId == outbackRefreshTokenGrant.FamilyId).ToListAsync();

    foreach (var grant in familyGrants)
    {
        grant.Resolved ??= DateTimeOffset.Now;
    }
}
```

This is more aggressive than RFC 7009 (which revokes a single token). It is a defensible
security hardening (if a token is revoked, the whole family is invalidated to prevent
replay), but it could be surprising behavior: a client that revokes one refresh token
(e.g. to log out one session) will inadvertently revoke all sessions derived from the same
authorization.

**Recommendation:**
- Document this behavior clearly in the OIDC-010 work item and in the API documentation.
- Consider making the family-revocation behavior configurable (e.g. a client-level or
  server-level flag) so that clients that expect single-token revocation can opt out.

---

#### S5 — `acr_values` levels are hardcoded

**Location:** `src/Outback/Rinsen.Outback/AcrValues.cs:22-28`
**Work item:** OIDC-008 (`acr_values`)

The `AcrValues` class hardcodes the supported ACR levels:

```csharp
public const string Level0 = "0";
public const string Level1 = "1";
private static readonly string[] Known = { Level0, Level1 };
```

If the identity provider supports additional ACR levels (e.g. `urn:mace:incommon:iap:silver`,
`https://auth0.com/acr/stepup`, or a custom URI-based ACR), the `AcrValues` class must be
modified and recompiled. This is a maintenance burden and limits the flexibility of the
ACR model.

**Recommendation:**
- Make the supported ACR levels configurable (e.g. via `IdentityOptions` or a
  configuration section) so that new levels can be added without code changes.
- Alternatively, accept any ACR value and let the login service decide whether it can be
  met (the current "unknown value is an `invalid_request`" behavior is stricter than
  necessary).

---

#### S6 — Consent form: `code_challenge` is not re-validated on submit

**Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs:322-387`
**Work item:** OIDC-001 (consent flow)

The `Consent` endpoint re-validates the `redirect_uri` and `scope` from the submitted form,
but it does not re-validate the `code_challenge`. The `code_challenge` is carried in a
hidden form field (`Consent.cshtml:19`):

```html
@Html.HiddenFor(m => m.CodeChallenge)
```

An attacker who can modify the HTML form (e.g. via XSS) could tamper with the
`code_challenge` hidden field. The code grant would then be created with the tampered
`code_challenge`, and the attacker would need to present a matching `code_verifier` at the
token endpoint to redeem the code.

**Risk assessment:** Low. The attacker would need to (a) have XSS on the consent page,
(b) know or guess the `code_verifier` (which is 128 characters of random data), or (c) be
the legitimate client (in which case they control the `code_verifier`). The anti-forgery
token prevents CSRF, and the `code_verifier` is high-entropy, so this is not a practical
attack.

**Recommendation:**
- Consider storing the `code_challenge` server-side (e.g. in a short-lived session or a
  signed cookie) rather than in a hidden form field, to eliminate the tampering surface
  entirely.
- At minimum, document that the consent form must not be rendered in a context where an
  attacker can modify the HTML.

---

### Low Severity

#### S7 — `ClaimsRequest.Parse` does not limit the size of the claims parameter

**Location:** `src/Outback/Rinsen.Outback/ClaimsRequest.cs:49-86`
**Work item:** OIDC-009 (`claims` parameter)

The `ClaimsRequest.Parse` method parses the `claims` parameter as JSON. There is no limit
on the size of the JSON document or the number of claims. A malicious client could send a
very large `claims` parameter (e.g. several megabytes) to cause excessive memory usage or
CPU consumption during parsing.

**Risk assessment:** Low. The `claims` parameter is sent by the client (a trusted party in
most deployments), and the JSON parser is efficient. However, a DoS attack is possible if
an untrusted client can send arbitrarily large `claims` parameters.

**Recommendation:**
- Consider adding a maximum size limit for the `claims` parameter (e.g. 64 KB) and
  returning an `invalid_request` error when the limit is exceeded.

---

#### S8 — `Revoke` endpoint: `token_type_hint` is accepted but not used

**Location:** `src/Outback/Rinsen.Outback/Models/RevokeModel.cs:22-23`
**Work item:** OIDC-010 (token revocation)

The `RevokeModel` accepts a `token_type_hint` parameter:

```csharp
[BindProperty(Name = "token_type_hint")]
public string TokenTypeHint { get; set; } = string.Empty;
```

The parameter is documented as "OPTIONAL. A hint indicating the type of the token
submitted for revocation: `access_token` or `refresh_token`." However, the implementation
does not use the hint to differentiate between access tokens and refresh tokens — it always
treats the token as a refresh token (looking it up in the `RefreshTokenGrants` table).

**Risk assessment:** Low. If a client sends an access token with
`token_type_hint=access_token`, the implementation will look it up in the
`RefreshTokenGrants` table and not find it, returning a `200` (per RFC 7009 §2.1). This
is acceptable behavior (the endpoint does not leak whether the token exists).

**Recommendation:**
- Consider supporting access-token revocation (if the access tokens are stored in a
  revocable form) or document that only refresh tokens can be revoked.

---

## Verified Correct (No Action Required)

The following security-critical paths were reviewed in detail and found to be correctly
implemented. They are listed here for traceability so that future reviewers do not
re-flag them.

#### V1 — `session_state` is derived from `sid` via SHA-256 (deterministic)

**Location:** `src/Outback/Rinsen.Outback/SessionState.cs:26-36`
**Work item:** OIDC-012 (`session_state`)

The `session_state` value is computed as `SHA256(sid)`, where `sid` is a 32-byte random
string generated at login:

```csharp
using var sha256 = SHA256.Create();
return WebEncoders.Base64UrlEncode(sha256.ComputeHash(Encoding.UTF8.GetBytes(sessionId)));
```

This is deterministic: the same `sid` always yields the same `session_state`. This is the
intended behavior (the `session_state` is stable for the session, so a Relying Party can
detect when the session changes). An attacker who knows the `sid` (e.g. from a leaked ID
token) could compute the `session_state`, but the `sid` is 256 bits of entropy and is not
exposed outside the ID token, so this is not a practical risk.

**Assessment:** Correct and secure. No action required.

---

#### V2 — `at_hash` is computed over the ASCII representation of the access token

**Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:286-291`
**Work item:** OIDC-006 (`at_hash`)

The `at_hash` is computed as `Base64UrlEncode(SHA256(accessToken).LeftHalf)`:

```csharp
var hash = SHA256.HashData(Encoding.ASCII.GetBytes(accessToken));
return WebEncoders.Base64UrlEncode(hash.AsSpan(0, hash.Length / 2).ToArray());
```

This is correct per OIDC Core §2.5 (the hash algorithm is the same as the JWT signing
algorithm, which is ES256/SHA-256). The access token is a JWT (ASCII), so the ASCII
encoding is appropriate.

**Assessment:** Correct. No action required.

---

#### V3 — `AcrValues.Meets` correctly handles a `null` session ACR

**Location:** `src/Outback/Rinsen.Outback/AcrValues.cs:103-113`
**Work item:** OIDC-008 (`acr_values`)

The `Meets` method returns `true` when the requested level is `< 0` (no ACR requirement).
If the session ACR is `null` (no ACR recorded) and the requested level is `> 0`, the
method returns `false` (because `Level(null)` returns `-1`, which is `< requested`).
This is the correct behavior: a session with no ACR does not meet any ACR requirement.

**Assessment:** Correct. No action required.

---

#### V4 — `Logout` endpoint: `id_token_hint` is accepted but not validated

**Location:** `src/Outback/Rinsen.Outback/Models/LogoutModel.cs:31-32`
**Work item:** OIDC-002 (RP-initiated logout)

The `LogoutModel` accepts an `id_token_hint` parameter:

```csharp
[FromQuery(Name = "id_token_hint")]
public string IdTokenHint { get; set; } = string.Empty;
```

The parameter is documented as "Accepted for protocol compatibility; the redirect decision
is based on the registered `post_logout_redirect_uri`." The `id_token_hint` is not
validated (e.g. the token is not verified to be a valid ID token issued to the client).
This is acceptable for protocol compatibility, but it means that the `id_token_hint`
cannot be used to scope the logout to a specific session (which is a feature of the OIDC
RP-Initiated Logout specification).

**Assessment:** Acceptable. No action required. The `id_token_hint` is accepted for
compatibility but intentionally not used for session scoping.

---

## Maintenance Findings

### Code Organization

#### M1 — `OAuthController` is large (977 lines)

**Location:** `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs`

The `OAuthController` handles seven endpoints (`authorize`, `consent`, `logout`, `token`,
`revoke`, `device_authorization`, `userinfo`) and is 977 lines long. This is a large
controller that would benefit from being split into multiple controllers (e.g.
`AuthorizeController`, `TokenController`, `LogoutController`, `DeviceController`,
`UserInfoController`).

**Recommendation:**
- Consider splitting the controller into smaller, single-responsibility controllers.
  This would improve readability, testability, and maintainability.

---

#### M2 — `TokenService` has multiple overloads of `CreateTokenResponseAsync`

**Location:** `src/Outback/Rinsen.Outback/JwtTokens/TokenService.cs:35-100`

The `TokenService` has four overloads of `CreateTokenResponseAsync`:

```csharp
public Task<AccessTokenResponse> CreateTokenResponseAsync(Client client, AuthorizationCodeGrant persistedGrant, string issuer)
public async Task<AccessTokenResponse> CreateTokenResponseAsync(Client client, AuthorizationCodeGrant persistedGrant, string? refreshToken, string issuer)
public async Task<AccessTokenResponse> CreateTokenResponseAsync(Client client, string issuer)
public async Task<AccessTokenResponse> CreateTokenResponseAsync(Client client, RefreshTokenGrant refreshTokenGrant, string refreshToken, string issuer)
```

The first overload delegates to the second, and the logic for deciding whether to issue a
refresh token / ID token is duplicated across the overloads. This could be simplified by
extracting the common logic into a private helper method.

**Recommendation:**
- Extract the common token-creation logic into a private helper method to reduce
  duplication and improve maintainability.

---

#### M3 — `ClientService` (identity provider) has repetitive update methods

**Location:** `src/OutbackApp/Rinsen.IdentityProvider/Outback/ClientService.cs:120-467`

The `ClientService` has six nearly identical methods for updating client properties
(`UpdateAllowedCorsOrigins`, `UpdateClientClaims`, `UpdateLoginRedirectUris`,
`UpdatePostLogoutRedirectUris`, `UpdateBackchannelLogoutUris`, `UpdateSupportedGrantTypes`).
Each method follows the same pattern: iterate over the updated collection, find or create
the corresponding entity, update the properties, and remove any entities that are no
longer present.

**Recommendation:**
- Consider extracting the common upsert logic into a generic helper method to reduce
  duplication.

---

### Code Duplication

#### M4 — Back-channel logout notification logic is duplicated

**Location:**
- `src/Outback/Rinsen.Outback/Controllers/OAuthController.cs:470-496`
  (`NotifyBackchannelLogoutAsync`)
- `src/OutbackApp/Rinsen.IdentityProvider/LoginService.cs:348-381`
  (`NotifyBackchannelLogoutAsync`)
- `src/OutbackApp/Rinsen.IdentityProvider/UserActivityService.cs:335-350`
  (`NotifyBackchannelLogoutAsync`)

Three methods perform the same logic: resolve the notifier, check the user, get the
subject/session ID, and call `NotifySessionEndedAsync`. The `OAuthController` and
`LoginService` versions are nearly identical (the only difference is that the
`OAuthController` uses an injected field while the `LoginService` resolves from the
request services). The `UserActivityService` version is slightly different (it takes the
`identityId` and `sessionId` as parameters rather than reading them from the principal).

**Recommendation:**
- Extract the common logic into a shared helper (e.g. a static method or a small service)
  to reduce duplication and ensure consistent behavior.

---

### Configuration

#### M5 — `AcrValues` levels are hardcoded (see S5)

**Location:** `src/Outback/Rinsen.Outback/AcrValues.cs:22-28`

The supported ACR levels are hardcoded in the `AcrValues` class. This is a maintenance
concern (see S5 for details).

**Recommendation:**
- Make the supported ACR levels configurable (see S5 for details).

---

#### M6 — `RateLimitingPolicies` is a static class with a single constant

**Location:** `src/Outback/Rinsen.Outback/RateLimiting.cs:16-19`

The `RateLimitingPolicies` class is a static class with a single constant:

```csharp
public static class RateLimitingPolicies
{
    public const string Credentials = "credentials";
}
```

This is fine for now, but if more rate-limiting policies are added (e.g. for the
`device_authorization` endpoint or the `revoke` endpoint), the class will grow. Consider
using an enum or a configuration-driven approach.

**Recommendation:**
- No action required at this time. Revisit if more rate-limiting policies are added.

---

### Test Coverage

#### M7 — Test coverage is comprehensive but some edge cases are not covered

The test coverage for the OIDC work items is comprehensive. Each work item has dedicated
tests that cover the happy path and the main error cases. However, some edge cases are not
covered:

- **OIDC-008 (`acr_values`):** The tests cover the case where the ACR is met and the case
  where it is not met, but they do not cover the case where the `acr_values` parameter
  contains multiple values (e.g. `acr_values=0 1`).
- **OIDC-009 (`claims` parameter):** The tests cover the case where a claim is requested
  and the case where an essential claim cannot be satisfied, but they do not cover the
  case where the `claims` parameter is a very large JSON document.
- **OIDC-011 (back-channel logout):** The tests cover the case where the token is delivered
  successfully and the case where it fails, but they do not cover the case where the
  `backchannel_logout_uri` is an internal IP address (SSRF scenario).

**Recommendation:**
- Add tests for the edge cases listed above.

---

## Recommendations (Prioritized)

| Priority | Finding | Recommendation |
|---|---|---|
| **P1** | S1 (Logout CSRF) | Restrict the state-changing behavior to `POST` only, or require an anti-forgery token. (Already tracked as HARD-003.) |
| **P1** | S2 (Back-channel logout SSRF) | Validate the `backchannel_logout_uri` at registration time (require `https`, reject private/link-local hosts). **Fixed (2026-12-06)** — see S2. |
| **P1** | S3 (Back-channel logout `iss`) | Throw a descriptive exception (or log a warning and skip) when the issuer cannot be resolved. **Fixed (2026-12-06)** — see S3. |
| **P2** | S4 (Revocation revokes family) | Document the behavior; consider making it configurable. |
| **P2** | S5/M5 (Hardcoded ACR levels) | Make the supported ACR levels configurable. |
| **P2** | S6 (Consent `code_challenge` tampering) | Store the `code_challenge` server-side rather than in a hidden form field. |
| **P3** | M1 (Large controller) | Split `OAuthController` into smaller controllers. |
| **P3** | M2 (TokenService overloads) | Extract the common token-creation logic into a helper method. |
| **P3** | M3 (ClientService repetition) | Extract the common upsert logic into a generic helper. |
| **P3** | M4 (Duplicated back-channel logout) | Extract the common logic into a shared helper. |
| **P3** | M7 (Test edge cases) | Add tests for the edge cases listed above. |
| **P3** | S7 (Claims parameter size) | Add a maximum size limit for the `claims` parameter. |
| **P3** | S8 (Revoke `token_type_hint`) | Document that only refresh tokens can be revoked. |

---

## Positive Observations

1. **Clean separation of concerns:** The protocol library (`Rinsen.Outback`) defines the
   contracts, and the identity provider (`Rinsen.IdentityProvider`) provides the concrete
   implementations. This is a clean separation that makes it easy to swap out the
   identity provider for a different one.

2. **Well-documented code:** The code is well-documented with XML doc comments. Each OIDC
   work item is referenced in the comments, making it easy to trace the implementation
   back to the specification.

3. **Comprehensive test coverage:** The tests are comprehensive. Each work item has
   dedicated tests that cover the happy path and the main error cases. The tests use
   fakes and in-memory databases, which makes them fast and reliable.

4. **Correct security-critical paths:** The PKCE implementation (code challenge/verifier),
   client authentication (secret hashing with PBKDF2), redirect-URI validation, and token
   signing (ES256) are all handled correctly.

5. **Defensive coding:** The code is defensive. For example, the `IsSessionStale` method
   treats a session without a parseable `auth_time` claim as stale (safe default), and the
   `ClaimsRequest.Parse` method fails closed (returns an invalid result) when the claims
   parameter is malformed.

6. **Consistent naming conventions:** The code follows consistent naming conventions and
   is easy to read.

7. **Good use of existing patterns:** The code follows the existing codebase patterns
   (e.g. the `GrantAccessor` follows the same "set Resolved" pattern used by the existing
   grant accessors, and the `ClientService` follows the same upsert pattern used by the
   existing client service).

8. **Rate limiting on credential endpoints:** The `token` and `revoke` endpoints are
   rate-limited, which mitigates brute-force and credential-stuffing attacks.

9. **Open-redirect protection:** The `post_logout_redirect_uri` is only honored when it is
   registered for a client and is an absolute `http(s)` URI, which prevents the logout
   endpoint from being abused as an open redirect.

10. **Refresh token reuse detection:** The refresh token implementation detects reuse of
    an already-consumed token and revokes the entire token family (RFC 9700 §10.5), which
    is a strong security hardening.

---

## Appendix: File-by-File Summary

| File | OIDC Item | Notes |
|---|---|---|
| `OAuthController.cs` | 001, 002, 003, 004, 008, 009, 010, 011, 012 | Main controller; large but well-organized |
| `WellKnownController.cs` | 010, 011 | Discovery document; correct |
| `AuthorizationCodeGrantTypeHandler.cs` | 001, 004, 005, 007, 008, 009 | Grant type handler; correct |
| `TokenService.cs` | 004, 005, 006, 007, 008, 009 | Token creation; correct |
| `AcrValues.cs` | 008 | ACR levels; hardcoded (S5) |
| `ClaimsRequest.cs` | 009 | Claims parameter parsing; correct |
| `SessionState.cs` | 012 | Session state derivation; correct |
| `IBackchannelLogoutNotifier.cs` | 011 | Interface; clean |
| `NoOpBackchannelLogoutNotifier.cs` | 011 | No-op default; clean |
| `ConsentModel.cs` | 001 | Consent form model; correct |
| `LogoutModel.cs` | 002 | Logout model; correct |
| `RevokeModel.cs` | 010 | Revoke model; correct |
| `AuthorizeModel.cs` | 003, 004, 008, 009 | Authorize model; correct |
| `ErrorResponse.cs` | 001, 002, 003, 004, 008, 009, 010 | Error responses; correct |
| `EssentialClaimNotSatisfiedException.cs` | 009 | Exception; clean |
| `AuthorizationCodeGrant.cs` | 004, 005, 007, 008, 009 | Grant model; correct |
| `RefreshTokenGrantTypeHandler.cs` | 007 | Refresh token handler; correct |
| `Client.cs` | 011 | Client model; correct |
| `ClientService.cs` (protocol) | 002, 010 | Client service; correct |
| `ClientValidator.cs` | 001, 002 | Validation; correct |
| `ClientIdentityHelper.cs` | 010 | Client identity; correct |
| `StandardClaims.cs` | 004, 005, 006, 007, 008, 011 | Claim constants; correct |
| `OpenIdConfiguration.cs` | 010, 011 | Discovery model; correct |
| `IGrantAccessor.cs` | 001, 010 | Grant accessor interfaces; correct |
| `IClientAccessor.cs` | 002 | Client accessor interface; correct |
| `IClientService.cs` | 002, 010 | Client service interface; correct |
| `ExtensionMethods.cs` (protocol) | 011 | DI registration; correct |
| `RateLimiting.cs` | 010 | Rate limiting; correct |
| `HashHelper.cs` | 010 | Secret hashing; correct |
| `SecretComparer.cs` | 001, 010 | Constant-time comparison; correct |
| `RandomStringGenerator.cs` | 007 | Random string generation; correct |
| `Authorize.cshtml` | 012 | Form_post view; correct |
| `BackchannelLogoutNotifier.cs` | 011 | Back-channel logout; SSRF surface (S2), `iss` issue (S3) |
| `LoginService.cs` | 005, 008, 011 | Login service; correct |
| `UserActivityService.cs` | 011 | User activity service; correct |
| `GrantAccessor.cs` | 001, 007, 010 | Grant accessor; family revocation (S4) |
| `ClientAccessor.cs` | 002, 011 | Client accessor; correct |
| `ClientService.cs` (identity) | 011 | Client service; repetitive (M3) |
| `UserInfoAccessor.cs` | 009 | User info accessor; correct |
| `TokenSigningAccessor.cs` | 006, 011 | Token signing; correct |
| `OutbackDbContext.cs` | 011 | DbContext; correct |
| `OutbackClient.cs` | 011 | Client entity; correct |
| `OutbackCodeGrant.cs` | 004, 005, 007, 008, 009 | Code grant entity; correct |
| `OutbackRefreshTokenGrant.cs` | 007 | Refresh token entity; correct |
| `OutbackClientBackchannelLogoutUri.cs` | 011 | Back-channel logout URI entity; correct |
| `BackupGenerator.cs` | 011 | Backup generator; correct |
| `BackupClient.cs` | 011 | Backup client model; correct |
| `BackupClientBackchannelLogoutUri.cs` | 011 | Backup back-channel logout URI; correct |
| `ExtensionMethods.cs` (identity) | 011 | DI registration; correct |
| `OutbackTableInstallation.cs` | 011 | DB installation; correct |
| `Consent.cshtml` | 001 | Consent view; correct |
