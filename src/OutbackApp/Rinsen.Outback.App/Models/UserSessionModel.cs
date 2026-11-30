using System;

namespace Rinsen.Outback.App.Models;

/// <summary>
/// A safe, display-only view of one of a user's active sessions. The raw
/// serialized auth ticket is intentionally excluded.
/// </summary>
public class UserSessionModel
{
    public string SessionId { get; set; } = string.Empty;

    public string IpAddress { get; set; } = string.Empty;

    public string UserAgent { get; set; } = string.Empty;

    public DateTimeOffset Created { get; set; }

    public DateTimeOffset Updated { get; set; }

    public DateTimeOffset Expires { get; set; }
}
