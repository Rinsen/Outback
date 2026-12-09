using System.Collections.Generic;

namespace Rinsen.Outback.Clients;

public class Client
{
    /// <summary>
    /// Unique identifier for this client
    /// </summary>
    public string ClientId { get; set; } = string.Empty;
    /// <summary>
    /// What type of client credentials this client uses.
    /// </summary>
    public ClientType ClientType { get; set; }

    /// <summary>
    /// Is consent required for this client
    /// </summary>
    public bool ConsentRequired { get; set; }

    /// <summary>
    /// Indicates if a client grant should be saved
    /// </summary>
    public bool SaveConsent { get; set; }

    /// <summary>
    /// For how long time should a consent be valid.
    /// <para>Value in minutes.</para>
    /// </summary>
    public int SavedConsentLifetime { get; set; }

    /// <summary>
    /// Controls if an refresh_token is added to the Token response
    /// </summary>
    public bool IssueRefreshToken { get; set; }

    /// <summary>
    /// Controls if an id_token is added to the Token response
    /// </summary>
    public bool IssueIdentityToken { get; set; }

    /// <summary>
    /// Lifetime in seconds
    /// </summary>
    public int RefreshTokenLifetime { get; set; }

    /// <summary>
    /// Lifetime in seconds
    /// </summary>
    public int AccessTokenLifetime { get; set; }

    /// <summary>
    /// Lifetime in seconds
    /// </summary>
    public int IdentityTokenLifetime { get; set; }

    /// <summary>
    /// Lifetime in seconds
    /// </summary>
    public int DeviceCodeUserCompletionLifetime { get; set; }

    /// <summary>
    /// Lifetime in seconds, maximum recommended value is 600 but default is 60 seconds
    /// </summary>
    public int AuthorityCodeLifetime { get; set; } = 60;
    /// <summary>
    /// If this is checked user claims will be added in identity token
    /// </summary>
    public bool AddUserInfoClaimsInIdentityToken { get; set; }

    /// <summary>
    /// STD-001: when true, this client MUST use Pushed Authorization Requests
    /// (RFC 9126) — the authorize endpoint rejects a direct authorization
    /// request (parameters in the query string) and only accepts a
    /// <c>request_uri</c> obtained from the PAR endpoint.
    /// </summary>
    public bool RequirePushedAuthorizationRequests { get; set; }

    public List<ClientClaim> ClientClaims { get; set; } = new List<ClientClaim>();

    public List<string> Secrets { get; set; } = new List<string>();

    public List<string> Scopes { get; set; } = new List<string>();

    /// <summary>
    /// The scopes the client is allowed to request, with their display name and
    /// description. Populated by the client accessor so consent screens can show
    /// human-readable scope information.
    /// </summary>
    public List<ClientScope> ScopeDetails { get; set; } = new List<ClientScope>();

    public List<string> SupportedGrantTypes { get; set; } = new List<string>();

    public List<string> LoginRedirectUris { get; set; } = new List<string>();

    public List<string> PostLogoutRedirectUris { get; set; } = new List<string>();

    /// <summary>
    /// OIDC-011: the back-channel logout URIs (OIDC Back-Channel Logout 1.0).
    /// When the End-User's session ends, the OpenID Provider POSTs a signed
    /// <c>logout_token</c> to each of these URIs so the Relying Party can tear
    /// down its own session. Empty when the client does not support back-channel
    /// logout.
    /// </summary>
    public List<string> BackchannelLogoutUris { get; set; } = new List<string>();

    public List<string> AllowedCorsOrigins { get; set; } = new List<string>();

}

public enum ClientType : byte
{
    /// <summary>
    /// Clients that have credentials with the AS are designated as "confidential clients"
    /// </summary>
    Confidential,
    /// <summary>
    /// Clients without credentials are called "public clients"
    /// </summary>
    Public
}

/// <summary>
/// A scope the client is allowed to request, with the display information a consent
/// screen needs to present it to the end user.
/// </summary>
public class ClientScope
{
    /// <summary>The scope name (e.g. <c>openid</c>, <c>profile</c>).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The human-readable name shown on the consent screen.</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>An optional description of what access the scope grants.</summary>
    public string Description { get; set; } = string.Empty;
}
