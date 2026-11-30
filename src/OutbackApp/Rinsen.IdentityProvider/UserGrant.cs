using System;

namespace Rinsen.IdentityProvider;

/// <summary>
/// A safe, display-only representation of one of a user's active grants,
/// unified across the four grant kinds (authorization code, refresh token,
/// device authorization, persisted). Contains no secret material — no raw
/// code, refresh token, or device code — so it can be returned to the API.
/// </summary>
public class UserGrant
{
    /// <summary>
    /// The grant kind discriminator: "code", "refresh_token", "device", or "persisted".
    /// </summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>
    /// The grant's primary key in its own table.
    /// </summary>
    public int GrantId { get; set; }

    /// <summary>
    /// The owning client's integer primary key.
    /// </summary>
    public int ClientId { get; set; }

    /// <summary>
    /// The owning client's display name.
    /// </summary>
    public string ClientName { get; set; } = string.Empty;

    public string Scope { get; set; } = string.Empty;

    public DateTimeOffset Created { get; set; }

    /// <summary>
    /// Expiry time, when the grant kind has one (device authorizations use
    /// the user-code expiration). Null when the kind has no expiry.
    /// </summary>
    public DateTimeOffset? Expires { get; set; }
}
