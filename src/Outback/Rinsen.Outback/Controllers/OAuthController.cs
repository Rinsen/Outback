using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Claims;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;

namespace Rinsen.Outback.Controllers;

[ApiController]
[Route("oauth")]
public class OAuthController : Controller
{
    /// <summary>
    /// OIDC-008: the query-string marker carried on the login return URL when a
    /// higher ACR was requested. Its presence means we already sent the End-User
    /// to the login screen once for this ACR requirement, so a second unmet
    /// attempt errors out instead of re-challenging forever (an infinite
    /// reauthentication loop).
    /// </summary>
    private const string AcrReauthMarker = "acr_reauth";

    private readonly IClientService _clientService;
    private readonly IEnumerable<IGrantTypeHandler> _grantTypeHandlers;
    private readonly ILogger<OAuthController> _logger;
    private readonly IUserInfoAccessor _userInfoAccessor;
    private readonly IRefreshTokenGrantAccessor _refreshTokenGrantAccessor;
    private readonly IBackchannelLogoutNotifier _backchannelLogoutNotifier;
    private readonly IPushedAuthorizationRequestStore _pushedAuthorizationRequestStore;

    /// <summary>
    /// STD-001: the lifetime of a Pushed Authorization Request in seconds
    /// (RFC 9126 §2.1.1: the lifetime SHOULD be ≤ 60 seconds).
    /// </summary>
    private const int PushedAuthorizationRequestLifetimeSeconds = 60;

    public OAuthController(
        IClientService clientService,
        IEnumerable<IGrantTypeHandler> grantTypeHandlers,
        ILogger<OAuthController> logger,
        IUserInfoAccessor userInfoAccessor,
        IRefreshTokenGrantAccessor refreshTokenGrantAccessor,
        IBackchannelLogoutNotifier backchannelLogoutNotifier,
        IPushedAuthorizationRequestStore pushedAuthorizationRequestStore)
    {
        _clientService = clientService;
        _grantTypeHandlers = grantTypeHandlers;
        _logger = logger;
        _userInfoAccessor = userInfoAccessor;
        _refreshTokenGrantAccessor = refreshTokenGrantAccessor;
        _backchannelLogoutNotifier = backchannelLogoutNotifier;
        _pushedAuthorizationRequestStore = pushedAuthorizationRequestStore;
    }

    /// <summary>
    /// The authorization endpoint (OAuth 2.1 / OIDC Core). Supports the
    /// <c>prompt</c> parameter (OIDC Core §3.1.2.1): <c>none</c> completes the
    /// request without any user interface (an error is returned when
    /// authentication or consent would be required), <c>login</c> forces
    /// reauthentication, <c>consent</c> forces the consent screen and
    /// <c>select_account</c> is accepted as a no-op (this Authorization Server
    /// has no account-selection UI, so the current account is used).
    /// </summary>
    /// <remarks>
    /// The endpoint is reachable without a session (<c>[AllowAnonymous]</c>)
    /// so that <c>prompt=none</c> can return <c>error=login_required</c> to the
    /// client. A request without a session and without <c>prompt=none</c> is
    /// challenged to the login screen, preserving the interactive flow.
    /// </remarks>
    [HttpGet]
    [AllowAnonymous]
    [Route("authorize")]
    public async Task<IActionResult> Authorize([FromQuery] AuthorizeModel model)
    {
        // STD-001: when a request_uri is present, the authorization-request
        // parameters come from the stored Pushed Authorization Request (RFC 9126
        // §2.1.1). The request is single-use and short-lived; presenting it a
        // second time, or after it has expired, is an invalid_request_uri.
        var parUsed = false;

        if (!string.IsNullOrEmpty(model.RequestUri))
        {
            var par = await _pushedAuthorizationRequestStore.ConsumeAsync(model.RequestUri);

            if (par is null)
            {
                _logger.LogWarning("request_uri {RequestUri} is invalid, already used, or expired", model.RequestUri);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequestUri });
            }

            // The client_id in the authorization request MUST match the client
            // that pushed the request (RFC 9126 §2.2).
            if (string.IsNullOrEmpty(model.ClientId) || !string.Equals(par.ClientId, model.ClientId, StringComparison.Ordinal))
            {
                _logger.LogWarning("client_id {ClientId} does not match the PAR request owner {OwnerClientId}", model.ClientId, par.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequestUri });
            }

            // Use the stored parameters; the query string only carried client_id
            // and request_uri.
            model = par.Parameters;
            parUsed = true;
        }
        else
        {
            // Direct authorization request (no PAR): the required parameters are
            // validated here explicitly. AuthorizeModel intentionally carries no
            // [Required] attributes because the PAR path omits most of these
            // parameters from the query string, and [ApiController] automatic
            // model-state validation would reject the request before this action
            // could distinguish the two modes.
            if (string.IsNullOrEmpty(model.ClientId) || string.IsNullOrEmpty(model.ResponseType) || string.IsNullOrEmpty(model.CodeChallenge))
            {
                _logger.LogWarning("Missing required authorization parameters for client {ClientId}", model.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }
        }

        if (parUsed || ModelState.IsValid)
        {
            var client = await _clientService.GetClient(model.ClientId);

            // STD-001: a client that requires Pushed Authorization Requests MUST
            // NOT be authorized with parameters in the query string — it must
            // present a request_uri obtained from the PAR endpoint.
            if (client.RequirePushedAuthorizationRequests && !parUsed)
            {
                _logger.LogWarning("Client {ClientId} requires Pushed Authorization Requests", client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            var grantTypeHandler = _grantTypeHandlers.SingleOrDefault(h => h.GrantType == "authorization_code");

            if (grantTypeHandler is not AuthorizationCodeGrantTypeHandler authorizationCodeGrantHandler)
            {
                _logger.LogWarning("Grant type {ResponseType} is not active for client {ClientId}", model.ResponseType, client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            if (model.ResponseType != "code")
            {
                _logger.LogWarning("Response type {ResponseType} is not valid for client {ClientId}", model.ResponseType, client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            if (string.IsNullOrEmpty(model.CodeChallengeMethod))
            {
                model.CodeChallengeMethod = "S256";
            }

            if (model.CodeChallengeMethod != "S256")
            {
                _logger.LogWarning("code_challenge_method {CodeChallengeMethod} is not supported for client {ClientId}", model.ResponseType, client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            if (!ClientValidator.IsScopeValid(client, model.Scope))
            {
                _logger.LogWarning("Client scopes {Scope} is not valid for client {ClientId}", model.Scope, client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidScope });
            }

            if (!ClientValidator.IsRedirectUriValid(client, model.RedirectUri))
            {
                _logger.LogWarning("Redirect uri {RedirectUri} is not valid for {ClientId}", model.RedirectUri, client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            // OIDC-003: validate the prompt parameter (OIDC Core §3.1.2.1).
            var prompts = model.Prompt.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

            foreach (var prompt in prompts)
            {
                if (prompt is not ("none" or "login" or "consent" or "select_account"))
                {
                    _logger.LogWarning("Unsupported prompt value {Prompt} for client {ClientId}", prompt, client.ClientId);

                    return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
                }
            }

            // OIDC-004: validate max_age (OIDC Core §3.1.3.4) — it is a number of
            // seconds, so a negative value is an invalid request.
            if (model.MaxAge is not null && model.MaxAge < 0)
            {
                _logger.LogWarning("Negative max_age {MaxAge} for client {ClientId}", model.MaxAge, client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            // OIDC-008: validate acr_values (OIDC Core §3.1.2.1) — every value
            // must be a known ACR level; an unknown value is an invalid request.
            if (!AcrValues.AllKnown(model.AcrValues))
            {
                _logger.LogWarning("Unsupported acr_values {AcrValues} for client {ClientId}", model.AcrValues, client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            // OIDC-009: validate the claims parameter (OIDC Core §5.5) — it must
            // be a JSON object of claim names; a URI (a remote claims document)
            // or malformed JSON is an invalid request.
            if (!ClaimsRequest.Parse(model.Claims).IsValid)
            {
                _logger.LogWarning("Invalid claims parameter for client {ClientId}", client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            var requestedAcrLevel = AcrValues.RequestedLevel(model.AcrValues);

            var none = prompts.Contains("none");
            var user = User;

            // The End-User is not authenticated (no session, or the session is
            // not authenticated). Handle the unauthenticated case first, because
            // prompt=none and the interactive flows react to it differently.
            if (user is null || user.Identity?.IsAuthenticated != true)
            {
                if (none)
                {
                    // prompt=none MUST NOT display any user-interface page, so the
                    // request cannot be completed silently.
                    return Redirect(BuildErrorRedirectUri(model, PromptNoneError(model)));
                }

                // No session: send the End-User to the login screen and back here.
                // OIDC-008: when a higher ACR is requested, mark the return URL so
                // a login that still cannot reach the level errors out instead of
                // looping back to the login screen forever.
                return await RedirectToLoginAsync(model, acrReauth: requestedAcrLevel > 0);
            }

            // The End-User is authenticated, so `user` is non-null from here on.

            // OIDC-012: the session_state value (OIDC Session Management 1.0),
            // derived from the session identifier (sid). It is stable for the
            // session, so a Relying Party can detect when the session changes.
            var sessionState = SessionState.Create(user.FindFirstValue(StandardClaims.SessionId));

            // OIDC-004: max_age (OIDC Core §3.1.3.4) — the last end-user
            // authentication is older than max_age, so the session is stale and
            // the End-User MUST reauthenticate.
            if (model.MaxAge is not null && IsSessionStale(user, model.MaxAge.Value))
            {
                if (none)
                {
                    // prompt=none MUST NOT display any user-interface page, so a
                    // stale session cannot be reauthenticated silently.
                    return Redirect(BuildErrorRedirectUri(model, PromptNoneError(model)));
                }

                // Stale session: end it and send the End-User to the login
                // screen (the prompt=login path).
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

                return await RedirectToLoginAsync(model);
            }

            // OIDC-008: acr_values (OIDC Core §3.1.2.1) — the session's achieved
            // ACR (the acr claim captured at login) must meet the requested level.
            if (requestedAcrLevel > 0 && !AcrValues.Meets(user.FindFirstValue(StandardClaims.AuthenticationContextClassReference), model.AcrValues))
            {
                if (none)
                {
                    // prompt=none MUST NOT display any user-interface page, so a
                    // session that does not meet the requested ACR cannot be
                    // reauthenticated silently.
                    return Redirect(BuildErrorRedirectUri(model, PromptNoneError(model)));
                }

                if (Request.Query.ContainsKey(AcrReauthMarker))
                {
                    // We already sent the End-User to the login screen once for
                    // this ACR requirement and the level still cannot be reached
                    // (e.g. the account has no 2FA). Error out instead of
                    // re-challenging forever.
                    _logger.LogWarning("Requested ACR {AcrValues} could not be met for client {ClientId}", model.AcrValues, client.ClientId);

                    return Redirect(BuildErrorRedirectUri(model, ErrorResponses.InteractionRequired));
                }

                // The session does not meet the requested ACR: end it and send the
                // End-User to the login screen, marking the return URL so a second
                // unmet attempt errors out instead of looping.
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

                return await RedirectToLoginAsync(model, acrReauth: true);
            }

            if (none)
            {
                // prompt=none MUST NOT display any user-interface page, so the
                // missing-consent case returns an error instead of a consent screen.
                string noneCode;
                if (client.ConsentRequired)
                {
                    noneCode = await authorizationCodeGrantHandler.GetCodeForExistingConsentAsync(client, user, model);

                    if (string.IsNullOrEmpty(noneCode))
                    {
                        // No valid consent and no consent screen is allowed.
                        return Redirect(BuildErrorRedirectUri(model, ErrorResponses.ConsentRequired));
                    }
                }
                else
                {
                    noneCode = await authorizationCodeGrantHandler.CreateCodeAndStoreCodeGrantAsync(client, user, model);
                }

                return BuildCodeResponse(model, client, noneCode, sessionState);
            }

            if (prompts.Contains("login"))
            {
                // prompt=login: force reauthentication even though a session
                // exists — end the current session and send the End-User to the
                // login screen.
                await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

                return await RedirectToLoginAsync(model);
            }

            string code;
            if (client.ConsentRequired)
            {
                if (prompts.Contains("consent"))
                {
                    // prompt=consent: present the consent screen even when a
                    // valid saved consent exists.
                    return View("Consent", BuildConsentModel(client, model));
                }

                code = await authorizationCodeGrantHandler.GetCodeForExistingConsentAsync(client, user, model);

                if (string.IsNullOrEmpty(code))
                {
                    // No valid consent — present the consent screen for the user to decide.
                    return View("Consent", BuildConsentModel(client, model));
                }
            }
            else
            {
                // prompt=consent is a no-op for a client that never requires
                // consent (there is no consent screen to present).
                // Generate and store grant
                code = await authorizationCodeGrantHandler.CreateCodeAndStoreCodeGrantAsync(client, user, model);
            }

            return BuildCodeResponse(model, client, code, sessionState);
        }

        var errorString = string.Join("; ", ModelState.Values.SelectMany(x => x.Errors).Select(x => x.ErrorMessage));

        _logger.LogWarning("Model validation failed for {ClientId} with errors {Errors}", model.ClientId, errorString);

        return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
    }

    /// <summary>
    /// STD-001: the Pushed Authorization Request endpoint (RFC 9126 §2.1). The
    /// client authenticates and POSTs the authorization-request parameters it
    /// would otherwise send in the query string of the authorize endpoint. The
    /// Authorization Server stores them under a unique, single-use
    /// <c>request_uri</c> with a short lifetime and returns it together with
    /// <c>expires_in</c>.
    /// </summary>
    /// <remarks>
    /// The endpoint is a protected resource: the client MUST authenticate
    /// (client_secret_basic or client_secret_post). The authorization-request
    /// parameters are validated up front so a client cannot push a request that
    /// would be rejected at the authorize endpoint.
    /// </remarks>
    [HttpPost]
    [AllowAnonymous]
    [Route("par")]
    [EnableRateLimiting(RateLimitingPolicies.Credentials)]
    public async Task<IActionResult> PushedAuthorizationRequest([FromForm] PushedAuthorizationRequestModel model)
    {
        // The client authenticates with client_secret_basic or client_secret_post
        // (the same methods as the token endpoint). Missing or invalid
        // credentials are rejected below.
        ClientIdentity clientIdentity;
        try
        {
            clientIdentity = ClientIdentityHelper.GetClientIdentity(model, Request.Headers);
        }
        catch (Exception e)
        {
            _logger.LogError(e, "Failed to get client credentials for PAR");

            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidClient });
        }

        Client client;
        try
        {
            client = await _clientService.GetClient(clientIdentity);
        }
        catch (Exception)
        {
            _logger.LogError("Client {clientId} is not found for PAR", clientIdentity.ClientId);

            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidClient });
        }

        // The stored parameters must carry the authenticated client's identifier
        // (a client_secret_basic request may not send client_id in the body).
        model.ClientId = client.ClientId;

        if (model.ResponseType != "code")
        {
            _logger.LogWarning("response_type {ResponseType} is not valid for PAR of client {ClientId}", model.ResponseType, client.ClientId);

            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
        }

        if (string.IsNullOrEmpty(model.CodeChallenge))
        {
            _logger.LogWarning("code_challenge is required for PAR of client {ClientId}", client.ClientId);

            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
        }

        if (!ClientValidator.IsScopeValid(client, model.Scope))
        {
            _logger.LogWarning("Client scopes {Scope} is not valid for PAR of client {ClientId}", model.Scope, client.ClientId);

            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidScope });
        }

        if (!ClientValidator.IsRedirectUriValid(client, model.RedirectUri))
        {
            _logger.LogWarning("Redirect uri {RedirectUri} is not valid for PAR of {ClientId}", model.RedirectUri, client.ClientId);

            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
        }

        var requestUri = $"urn:ietf:params:oauth:request_uri:{Guid.NewGuid():N}";

        var now = DateTimeOffset.UtcNow;

        var par = new PushedAuthorizationRequest
        {
            RequestUri = requestUri,
            ClientId = client.ClientId,
            Parameters = model.ToAuthorizeModel(),
            Created = now,
            Expires = now.AddSeconds(PushedAuthorizationRequestLifetimeSeconds),
        };

        await _pushedAuthorizationRequestStore.SaveAsync(par);

        AddCacheControlHeader();

        return Json(new PushedAuthorizationRequestResponse
        {
            RequestUri = requestUri,
            ExpiresIn = PushedAuthorizationRequestLifetimeSeconds,
        });
    }

    /// <summary>
    /// The consent decision. The user has been shown the scopes the client is
    /// requesting; authorizing records the consent (when the client saves consent)
    /// and issues the code, denying redirects back to the client with
    /// <c>error=access_denied</c>.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [Route("consent")]
    public async Task<IActionResult> Consent([FromForm] ConsentModel model)
    {
        if (!ModelState.IsValid)
        {
            return View("Consent", model);
        }

        var authorizeModel = model.ToAuthorizeModel();

        Client client;
        try
        {
            client = await _clientService.GetClient(authorizeModel.ClientId);
        }
        catch (Exception)
        {
            _logger.LogError("Client {clientId} is not found for consent", authorizeModel.ClientId);

            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidClient });
        }

        var grantTypeHandler = _grantTypeHandlers.SingleOrDefault(h => h.GrantType == "authorization_code");

        if (grantTypeHandler is not AuthorizationCodeGrantTypeHandler authorizationCodeGrantHandler)
        {
            _logger.LogWarning("Grant type authorization_code is not active for client {ClientId}", client.ClientId);

            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
        }

        // Re-validate the redirect URI and scope now that we are about to act on the
        // user's decision, so a tampered consent form cannot open a redirect or grant a
        // scope the client is not allowed to request.
        if (!ClientValidator.IsRedirectUriValid(client, authorizeModel.RedirectUri))
        {
            _logger.LogWarning("Redirect uri {RedirectUri} is not valid for consent of {ClientId}", authorizeModel.RedirectUri, client.ClientId);

            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
        }

        if (!ClientValidator.IsScopeValid(client, authorizeModel.Scope))
        {
            _logger.LogWarning("Client scopes {Scope} is not valid for consent of client {ClientId}", authorizeModel.Scope, client.ClientId);

            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidScope });
        }

        if (model.Authorize)
        {
            await authorizationCodeGrantHandler.SaveConsentAsync(client, User, authorizeModel);

            var code = await authorizationCodeGrantHandler.CreateCodeAndStoreCodeGrantAsync(client, User, authorizeModel);

            // OIDC-012: the session_state value (OIDC Session Management 1.0),
            // derived from the session identifier (sid).
            var sessionState = SessionState.Create(User.FindFirstValue(StandardClaims.SessionId));

            return BuildCodeResponse(authorizeModel, client, code, sessionState);
        }

        // The user denied the request — redirect back to the client with access_denied.
        return Redirect(BuildErrorRedirectUri(authorizeModel, ErrorResponses.AccessDenied));
    }

    /// <summary>
    /// OIDC-002: RP-initiated logout (the <c>end_session_endpoint</c>). Ends the
    /// end-user session — the authentication cookie is removed and, when a session
    /// store is configured (SqlTicketStore), the server-side ticket is deleted —
    /// and, when a <c>post_logout_redirect_uri</c> is supplied and registered for a
    /// client, redirects the user there with the <c>state</c> echoed back.
    /// </summary>
    /// <remarks>
    /// A <c>post_logout_redirect_uri</c> that is not registered for any client is
    /// never honored: the session is still ended, but the user is not redirected,
    /// so the endpoint can never be abused as an open redirect.
    /// </remarks>
    [HttpGet]
    [HttpPost]
    [Route("logout")]
    public async Task<IActionResult> Logout([FromQuery] LogoutModel model)
    {
        // For POST the parameters may arrive in the form body instead of the query
        // string, so pick them up from the form when present.
        if (Request.HasFormContentType)
        {
            if (Request.Form.TryGetValue("post_logout_redirect_uri", out var formRedirectUri) && !StringValues.IsNullOrEmpty(formRedirectUri))
            {
                model.PostLogoutRedirectUri = formRedirectUri.ToString();
            }

            if (Request.Form.TryGetValue("state", out var formState) && !StringValues.IsNullOrEmpty(formState))
            {
                model.State = formState.ToString();
            }
        }

        string? redirectUri = null;

        if (!string.IsNullOrEmpty(model.PostLogoutRedirectUri))
        {
            var client = await _clientService.FindClientByPostLogoutRedirectUriAsync(model.PostLogoutRedirectUri);

            if (client is not null && IsSafePostLogoutRedirectUri(model.PostLogoutRedirectUri))
            {
                redirectUri = model.PostLogoutRedirectUri;
            }
            else
            {
                _logger.LogWarning("post_logout_redirect_uri {PostLogoutRedirectUri} is not registered for any client, refusing to redirect", model.PostLogoutRedirectUri);
            }
        }

        // OIDC-011: back-channel logout (OIDC Back-Channel Logout 1.0). Before
        // the session is ended, notify the Relying Parties (clients with a
        // backchannel_logout_uri) that the End-User's session is ending, so they
        // can tear down their own sessions. The sid/sub are read from the
        // authenticated principal before the cookie is removed.
        await NotifyBackchannelLogoutAsync();

        // End the session: removes the authentication cookie and, when a session
        // store is configured (SqlTicketStore), the server-side ticket.
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);

        if (redirectUri is not null)
        {
            var uri = redirectUri;

            if (!string.IsNullOrEmpty(model.State))
            {
                uri = QueryHelpers.AddQueryString(uri, "state", model.State);
            }

            return Redirect(uri);
        }

        return Content("You have been signed out.", "text/plain");
    }

    /// <summary>
    /// OIDC-011: asks the back-channel logout notifier to notify the Relying
    /// Parties that the End-User's session is ending. The notifier is injected
    /// (hosts without the identity provider use the no-op default registered by
    /// <c>AddRinsenOutback</c>). Any failure is logged and never prevents the
    /// logout.
    /// </summary>
    private async Task NotifyBackchannelLogoutAsync()
    {
        var user = HttpContext.User;

        if (user is null || user.Identity is null || !user.Identity.IsAuthenticated)
        {
            return;
        }

        var subjectId = user.FindFirstValue(StandardClaims.Subject);

        if (string.IsNullOrEmpty(subjectId))
        {
            return;
        }

        var sessionId = user.FindFirstValue(StandardClaims.SessionId);

        try
        {
            await _backchannelLogoutNotifier.NotifySessionEndedAsync(subjectId, sessionId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Back-channel logout notification for subject {SubjectId} failed", subjectId);
        }
    }

    /// <summary>
    /// Only absolute http(s) URIs are acceptable post-logout redirect targets.
    /// </summary>
    private static bool IsSafePostLogoutRedirectUri(string uri)
    {
        return Uri.TryCreate(uri, UriKind.Absolute, out var absolute)
            && (absolute.Scheme == Uri.UriSchemeHttp || absolute.Scheme == Uri.UriSchemeHttps);
    }

    /// <summary>
    /// OIDC Core §3.1.2.1: the error to return when <c>prompt=none</c> cannot
    /// be completed without a user interface — <c>login_required</c> when the
    /// <c>openid</c> scope is requested, <c>interaction_required</c> otherwise.
    /// </summary>
    private static string PromptNoneError(AuthorizeModel model)
    {
        return model.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Contains("openid")
            ? ErrorResponses.LoginRequired
            : ErrorResponses.InteractionRequired;
    }

    /// <summary>
    /// OIDC-004: determines whether the session's last end-user authentication
    /// (the <c>auth_time</c> claim captured at login) is older than
    /// <paramref name="maxAge"/> seconds. A session without a parseable
    /// <c>auth_time</c> claim is treated as stale (safe default: force
    /// reauthentication when <c>max_age</c> is requested).
    /// </summary>
    private static bool IsSessionStale(ClaimsPrincipal user, int maxAge)
    {
        var authTimeClaim = user.FindFirst(StandardClaims.AuthenticationTime);

        if (authTimeClaim is null || !long.TryParse(authTimeClaim.Value, out var authTime))
        {
            return true;
        }

        return DateTimeOffset.UtcNow.ToUnixTimeSeconds() - authTime > maxAge;
    }

    /// <summary>
    /// Sends the End-User to the login screen (a challenge on the cookie
    /// scheme, which redirects to the scheme's login path) with a return URL
    /// back to this authorization request.
    /// </summary>
    /// <remarks>
    /// <c>login</c> is stripped from the <c>prompt</c> in the return URL so
    /// the post-login return does not re-challenge (an infinite
    /// reauthentication loop); the remaining prompt values are preserved so
    /// they still apply after reauthentication (e.g. <c>prompt=login consent</c>
    /// returns with <c>prompt=consent</c>).
    /// </remarks>
    /// <param name="acrReauth">
    /// When true (OIDC-008), the <c>acr_reauth</c> marker is added to the
    /// return URL so that a login that still cannot reach the requested ACR
    /// errors out instead of looping back to the login screen forever.
    /// </param>
    private async Task<IActionResult> RedirectToLoginAsync(AuthorizeModel model, bool acrReauth = false)
    {
        var query = QueryHelpers.ParseQuery(Request.QueryString.Value);

        if (query.TryGetValue("prompt", out var promptValues))
        {
            var kept = promptValues.ToString()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(p => !string.Equals(p, "login", StringComparison.Ordinal))
                .ToList();

            if (kept.Count == 0)
            {
                query.Remove("prompt");
            }
            else
            {
                query["prompt"] = string.Join(' ', kept);
            }
        }

        if (acrReauth)
        {
            query[AcrReauthMarker] = "1";
        }

        // Build the return URL as a plain string: appending to a PathString
        // would percent-encode the '?' query separator.
        var returnUrl = (Request.PathBase + Request.Path).ToString();

        if (query.Count > 0)
        {
            returnUrl += "?" + string.Join("&", query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value.ToString())}"));
        }

        await HttpContext.ChallengeAsync(CookieAuthenticationDefaults.AuthenticationScheme, new AuthenticationProperties
        {
            RedirectUri = returnUrl,
        });

        return new EmptyResult();
    }

    private static string BuildRedirectUri(AuthorizeModel model, string code, string? sessionState)
    {
        var uri = model.RedirectUri;

        uri = QueryHelpers.AddQueryString(uri, "code", code);

        if (!string.IsNullOrEmpty(model.State))
        {
            uri = QueryHelpers.AddQueryString(uri, "state", model.State);
        }

        // OIDC-012: the opaque session_state value (OIDC Session Management 1.0).
        if (!string.IsNullOrEmpty(sessionState))
        {
            uri = QueryHelpers.AddQueryString(uri, "session_state", sessionState);
        }

        if (!string.IsNullOrEmpty(model.Scope))
        {
            uri = QueryHelpers.AddQueryString(uri, "scope", model.Scope);
        }

        return uri;
    }

    private static string BuildErrorRedirectUri(AuthorizeModel model, string error)
    {
        var uri = QueryHelpers.AddQueryString(model.RedirectUri, "error", error);

        if (!string.IsNullOrEmpty(model.State))
        {
            uri = QueryHelpers.AddQueryString(uri, "state", model.State);
        }

        return uri;
    }

    private static ConsentModel BuildConsentModel(Client client, AuthorizeModel model)
    {
        // Present only the scopes the client actually requested (consent must be
        // specific, RFC 6749 §3.3), with the friendly names when the client accessor
        // provides them.
        var requested = model.Scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

        var scopes = client.ScopeDetails.Where(s => requested.Contains(s.Name)).ToList();

        if (scopes.Count == 0)
        {
            scopes = requested.Select(name => new ClientScope { Name = name }).ToList();
        }

        return new ConsentModel
        {
            ClientId = client.ClientId,
            RedirectUri = model.RedirectUri,
            Scope = model.Scope,
            State = model.State,
            CodeChallenge = model.CodeChallenge,
            CodeChallengeMethod = model.CodeChallengeMethod,
            ResponseType = model.ResponseType,
            ResponseMode = model.ResponseMode,
            Nonce = model.Nonce,
            Scopes = scopes,
        };
    }

    /// <summary>
    /// Builds the authorization response for a freshly issued code, honoring the
    /// requested response mode (a 302 redirect by default, or the form_post response
    /// mode when requested).
    /// </summary>
    /// <param name="sessionState">
    /// OIDC-012: the opaque <c>session_state</c> value (OIDC Session Management
    /// 1.0), included in both response modes so a Relying Party can maintain the
    /// End-User's session and detect when it changes.
    /// </param>
    private IActionResult BuildCodeResponse(AuthorizeModel model, Client client, string code, string? sessionState)
    {
        // If no redirect_uri is provided but the client have only one redirect uri we use that uri (2.3.3).
        if (string.IsNullOrEmpty(model.RedirectUri))
        {
            model.RedirectUri = client.LoginRedirectUris.Single();
        }

        return model.ResponseMode switch
        {
            // Return code in a view that is posted to the client application
            // https://openid.net/specs/oauth-v2-form-post-response-mode-1_0.html
            "form_post" => View(new AuthorizeResponse
            {
                Code = code,
                FormPostUri = model.RedirectUri,
                Scope = model.Scope,
                SessionState = sessionState,
                State = model.State
            }),
            _ => Redirect(BuildRedirectUri(model, code, sessionState)),// Redirect the code response as a 302 Redirect
        };
    }

    [HttpPost]
    [AllowAnonymous]
    [Route("token")]
    [EnableRateLimiting(RateLimitingPolicies.Credentials)]
    public async Task<IActionResult> Token([FromForm] TokenModel model)
    {
        if (ModelState.IsValid)
        {
            ClientIdentity clientIdentity;
            try
            {
                clientIdentity = ClientIdentityHelper.GetClientIdentity(model, Request.Headers);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to get client credentials");

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            Client client;
            try
            {
                client = await _clientService.GetClient(clientIdentity);
            }
            catch (Exception)
            {
                _logger.LogError("Client {clientId} is not found", model.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidClient });
            }

            if (!ClientValidator.IsGrantTypeSupported(client, model.GrantType))
            {
                _logger.LogError("Grant is not supported {grantType} for client {clientId}", model.GrantType, client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidGrant });
            }

            var grantTypeHandler = _grantTypeHandlers.SingleOrDefault(h => h.GrantType == model.GrantType);

            if (grantTypeHandler == default)
            {
                _logger.LogError("No grant type handler found for grant type {grantType}", model.GrantType);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidGrant });
            }

            var result = await grantTypeHandler.GetTokenAsync(model, client, GetIssuer());

            if (result.IsError)
            {
                return BadRequest(result.ErrorResponse);
            }
            
            AddCorsHeaderIfRequiredAndSupported(client);
            AddCacheControlHeader();

            return Json(result.AccessTokenResponse);
        }

        return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
    }

    /// <summary>
    /// OIDC-010: the token revocation endpoint (RFC 7009). A client authenticates
    /// and submits a token to revoke. Revoking a refresh token marks the grant (and,
    /// per policy, its rotation family) as resolved so it can no longer be used.
    /// Per RFC 7009 §2.1 the endpoint answers <c>200</c> for an unknown or already
    /// revoked token (so responses do not leak which tokens exist); a token that
    /// belongs to a different client is rejected with <c>400</c>.
    /// </summary>
    [HttpPost]
    [AllowAnonymous]
    [Route("revoke")]
    [EnableRateLimiting(RateLimitingPolicies.Credentials)]
    public async Task<IActionResult> Revoke([FromForm] RevokeModel model)
    {
        if (ModelState.IsValid)
        {
            ClientIdentity clientIdentity;
            try
            {
                clientIdentity = ClientIdentityHelper.GetClientIdentity(model, Request.Headers);
            }
            catch (Exception e)
            {
                _logger.LogError(e, "Failed to get client credentials for revocation");

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidClient });
            }

            Client client;
            try
            {
                client = await _clientService.GetClient(clientIdentity);
            }
            catch (Exception)
            {
                _logger.LogError("Client {clientId} is not found", model.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidClient });
            }

            var grant = await _refreshTokenGrantAccessor.RevokeRefreshTokenAsync(model.Token, client.ClientId);

            if (grant == default)
            {
                // RFC 7009 §2.1: an unrecognized token is answered with 200 so the
                // response does not reveal whether the token exists.
                AddCacheControlHeader();

                return Ok();
            }

            if (!string.Equals(grant.ClientId, client.ClientId, StringComparison.Ordinal))
            {
                // The token belongs to a different client: reject it (consistent with
                // the refresh flow's client-ownership check).
                _logger.LogWarning("Client {clientId} attempted to revoke a token owned by {ownerClientId}", client.ClientId, grant.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidGrant });
            }

            AddCorsHeaderIfRequiredAndSupported(client);
            AddCacheControlHeader();

            return Ok();
        }

        return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
    }

    [HttpPost]
    [Route("device_authorization")]
    public async Task<IActionResult> DeviceAuthorization(DeviceAuthorizationRequestModel deviceAuthorizationModel)
    {
        if (ModelState.IsValid)
        {
            var client = await _clientService.GetClient(deviceAuthorizationModel.ClientId);

            if (!client.SupportedGrantTypes.Any(g => g == "urn:ietf:params:oauth:grant-type:device_code"))
            {
                _logger.LogWarning("Client {ClientId} does not support device authorization code grant", deviceAuthorizationModel.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidGrant });
            }

            var scope = string.Empty;
            if (string.IsNullOrEmpty(deviceAuthorizationModel.Scope))
            {
                scope = string.Join(' ', client.Scopes);
            }
            else if (!ClientValidator.IsScopeValid(client, deviceAuthorizationModel.Scope))
            {
                _logger.LogWarning("Client scopes {Scope} is not valid for client {ClientId}", deviceAuthorizationModel.Scope, client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidScope });
            }
            else
            {
                scope = deviceAuthorizationModel.Scope;
            }

            var grantTypeHandler = _grantTypeHandlers.SingleOrDefault(h => h.GrantType == "urn:ietf:params:oauth:grant-type:device_code");

            if (grantTypeHandler is not DeviceCodeGrantTypeHandler deviceCodeGrantTypeHandler)
            {
                _logger.LogWarning("Grant type device code is not active for client {ClientId}", client.ClientId);

                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            var deviceAuthorizationGrantRequest = await deviceCodeGrantTypeHandler.GetDeviceCodeGrantAsync(client, scope);

            if (deviceAuthorizationGrantRequest == default)
            {
                return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
            }

            var verificationUri = $"{GetIssuer()}/device";

            return Json(new DeviceAuthorizationResponse
            {
                DeviceCode = deviceAuthorizationGrantRequest.DeviceCode,
                UserCode = deviceAuthorizationGrantRequest.UserCode,
                ExpiresIn = client.DeviceCodeUserCompletionLifetime,
                Interval = deviceAuthorizationGrantRequest.Interval,
                VerificationUri = verificationUri,
                VerificationUriComplete = $"{verificationUri}?user_code={deviceAuthorizationGrantRequest.UserCode}"
            });
        }

        return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
    }

    [HttpGet]
    [HttpPost]
    [Authorize]
    [Route("userinfo")]
    public async Task<IActionResult> UserInfo()
    {
        if (!(User?.Identity?.IsAuthenticated ?? false))
        {
            return Unauthorized();
        }

        var subjectId = User.FindFirst("sub")?.Value;
        if (string.IsNullOrEmpty(subjectId))
        {
            _logger.LogWarning("No subject (sub) claim found on principal for userinfo request");
            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest, ErrorDescription = "Missing subject" });
        }

        var scopeClaim = User.FindFirst("scope")?.Value;
        var scopes = new List<string>();
        if (!string.IsNullOrEmpty(scopeClaim))
        {
            scopes = scopeClaim.Split(' ').ToList();
        }
        else
        {
            _logger.LogWarning("No scope claim found on principal for userinfo request for subject {SubjectId}", subjectId);
        }

        Dictionary<string, string> userInfoClaims;
        try
        {
            userInfoClaims = await _userInfoAccessor.GetUserInfoClaims(subjectId, scopes);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get userinfo claims for subject {SubjectId}", subjectId);
            return BadRequest(new ErrorResponse { Error = ErrorResponses.InvalidRequest });
        }

        // Ensure 'sub' is always included per OIDC spec
        userInfoClaims["sub"] = subjectId;

        AddCacheControlHeader();

        return Json(userInfoClaims);
    }

    private void AddCorsHeaderIfRequiredAndSupported(Client client)
    {
        if (Request.Headers.TryGetValue("Origin", out var origin))
        {
            if (StringValues.IsNullOrEmpty(origin))
            {
                _logger.LogInformation("No content of Origin header found");
            }
            else
            {
                if (client.AllowedCorsOrigins.Contains(origin.ToString()))
                {
                    Response.Headers.AccessControlAllowOrigin = origin;
                }
                else
                {
                    _logger.LogError("No valid origin {origin} found for client {clientId}", origin.ToString(), client.ClientId);
                }
            }
        }
    }

    private void AddCacheControlHeader()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
    }

    private string GetIssuer()
    {
        return HttpContext.Request.Scheme + "://" + HttpContext.Request.Host.ToString();
    }



}
