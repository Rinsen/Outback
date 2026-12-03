# OIDC-002 · [P1] Implement RP-initiated logout (`end_session_endpoint`)

**Area:** 1 · OIDC Core Protocol Compliance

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
