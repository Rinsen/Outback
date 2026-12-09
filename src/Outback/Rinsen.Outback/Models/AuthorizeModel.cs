using Microsoft.AspNetCore.Mvc;

namespace Rinsen.Outback.Models;

public class AuthorizeModel
{
    /// <summary>
    /// Gets or sets the client identifier provided in the query string.
    /// </summary>
    /// <remarks>
    /// Required for a direct authorization request. It is validated explicitly by
    /// the authorize endpoint (rather than with <c>[Required]</c>) because the
    /// Pushed Authorization Request path (RFC 9126, STD-001) omits most of these
    /// parameters from the query string, and <c>[ApiController]</c> automatic
    /// model-state validation would otherwise reject the request before the
    /// action can distinguish the two modes.
    /// </remarks>
    [FromQuery(Name = "client_id")]
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the code challenge used for PKCE (Proof Key for Code Exchange) authentication.
    /// </summary>
    /// <remarks>
    /// Required for a direct authorization request. It is validated explicitly by
    /// the authorize endpoint (see <see cref="ClientId"/> for why <c>[Required]</c>
    /// is not used).
    /// </remarks>
    [FromQuery(Name = "code_challenge")]
    public string CodeChallenge { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the code challenge method used in the authorization process.
    /// </summary>
    [FromQuery(Name = "code_challenge_method")]
    public string CodeChallengeMethod { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the unique identifier for the request, used to prevent replay attacks.
    /// </summary>
    [FromQuery(Name = "nonce")]
    public string Nonce { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the URI to which the user will be redirected after completing the operation.
    /// </summary>
    [FromQuery(Name = "redirect_uri")]
    public string RedirectUri { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the response type parameter for the request.
    /// </summary>
    /// <remarks>
    /// Required for a direct authorization request. It is validated explicitly by
    /// the authorize endpoint (see <see cref="ClientId"/> for why <c>[Required]</c>
    /// is not used).
    /// </remarks>
    [FromQuery(Name = "response_type")]
    public string ResponseType { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the response mode used to determine how the response data is formatted.
    /// </summary>
    [FromQuery(Name = "response_mode")]
    public string ResponseMode { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the scope of the query, typically used to specify the context or range of the operation.
    /// </summary>
    [FromQuery(Name = "scope")]
    public string Scope { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the state parameter from the query string.
    /// </summary>
    [FromQuery(Name = "state")]
    public string State { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the prompt parameter (OIDC Core §3.1.2.1): a space-delimited
    /// list of <c>none</c>, <c>login</c>, <c>consent</c> and/or <c>select_account</c>.
    /// </summary>
    /// <remarks>
    /// <c>none</c> forbids any user interface (an error is returned when
    /// authentication or consent would be required), <c>login</c> forces
    /// reauthentication, <c>consent</c> forces the consent screen and
    /// <c>select_account</c> asks the Authorization Server to let the End-User
    /// pick an account.
    /// </remarks>
    [FromQuery(Name = "prompt")]
    public string Prompt { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the maximum authentication age in seconds (OIDC Core §3.1.3.4).
    /// </summary>
    /// <remarks>
    /// When supplied, the Authorization Server MUST force reauthentication if the
    /// last end-user authentication is older than this many seconds; otherwise the
    /// existing session is reused.
    /// </remarks>
    [FromQuery(Name = "max_age")]
    public int? MaxAge { get; set; }

    /// <summary>
    /// Gets or sets the Authentication Context Class References (OIDC Core §3.1.2.1):
    /// a space-delimited list of ACR levels the client wants the authentication to
    /// satisfy (e.g. <c>0</c> = password, <c>1</c> = password + 2FA).
    /// </summary>
    /// <remarks>
    /// When supplied, the Authorization Server MUST authenticate at (or force
    /// reauthentication to reach) the requested level, and MUST return an error
    /// when the level cannot be met. Unknown values are an
    /// <c>invalid_request</c>. The achieved level is reported in the ID token's
    /// <c>acr</c> claim (OIDC Core §2.5).
    /// </remarks>
    [FromQuery(Name = "acr_values")]
    public string AcrValues { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets the Claims parameter (OIDC Core §5.5): a JSON object whose
    /// keys are the claims the client wants in the ID token. Each value may carry
    /// an <c>essential</c> flag marking the claim as required.
    /// </summary>
    /// <remarks>
    /// Requested claims are included in the ID token when they are available for
    /// the granted scopes; an <c>essential</c> claim that cannot be satisfied is
    /// an <c>invalid_request</c>. A URI value (a remote claims document) is not
    /// supported and is rejected.
    /// </remarks>
    [FromQuery(Name = "claims")]
    public string Claims { get; set; } = string.Empty;

    /// <summary>
    /// STD-001: the single-use <c>request_uri</c> from a Pushed Authorization
    /// Request (RFC 9126 §2.1). When present, the authorization-request
    /// parameters are read from the stored PAR request instead of the query
    /// string.
    /// </summary>
    /// <remarks>
    /// A <c>request_uri</c> is single-use and short-lived; presenting it a
    /// second time, or after it has expired, is an <c>invalid_request_uri</c>.
    /// </remarks>
    [FromQuery(Name = "request_uri")]
    public string RequestUri { get; set; } = string.Empty;
}
