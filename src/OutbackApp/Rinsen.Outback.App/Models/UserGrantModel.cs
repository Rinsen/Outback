using System;

namespace Rinsen.Outback.App.Models;

/// <summary>
/// A safe, display-only view of one of a user's active grants. Raw secret
/// material (code, refresh token, device code) is intentionally excluded.
/// </summary>
public class UserGrantModel
{
    /// <summary>
    /// The grant kind discriminator: "code", "refresh_token", "device", or "persisted".
    /// </summary>
    public string Kind { get; set; } = string.Empty;

    public int GrantId { get; set; }

    public int ClientId { get; set; }

    public string ClientName { get; set; } = string.Empty;

    public string Scope { get; set; } = string.Empty;

    public DateTimeOffset Created { get; set; }

    public DateTimeOffset? Expires { get; set; }
}
