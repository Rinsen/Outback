using Microsoft.AspNetCore.Mvc;

namespace Rinsen.Outback.Models;

/// <summary>
/// The RP-initiated logout request (OIDC RP-Initiated Logout 1.0).
/// </summary>
public class LogoutModel
{
    /// <summary>
    /// OPTIONAL. A URL that the user's User-Agent will be redirected to after the
    /// logout is completed. The URI must be pre-registered for a client; an
    /// unregistered URI is never honored (no open redirect).
    /// </summary>
    [FromQuery(Name = "post_logout_redirect_uri")]
    public string PostLogoutRedirectUri { get; set; } = string.Empty;

    /// <summary>
    /// OPTIONAL. An opaque value used by the RP to maintain state between the
    /// logout request and the callback to <c>post_logout_redirect_uri</c>. It is
    /// echoed back on the redirect.
    /// </summary>
    [FromQuery(Name = "state")]
    public string State { get; set; } = string.Empty;

    /// <summary>
    /// OPTIONAL. A token that was issued to the RP and is associated with the
    /// end-user session. Accepted for protocol compatibility; the redirect
    /// decision is based on the registered <c>post_logout_redirect_uri</c>.
    /// </summary>
    [FromQuery(Name = "id_token_hint")]
    public string IdTokenHint { get; set; } = string.Empty;
}
