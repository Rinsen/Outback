using System;

namespace Rinsen.IdentityProvider.Outback.Entities;

public class OutbackRefreshTokenGrant
{
    public int Id { get; set; }

    public int ClientId { get; set; }

    public Guid SubjectId { get; set; }

    public string RefreshToken { get; set; } = string.Empty;

    public Guid FamilyId { get; set; }

    public string Scope { get; set; } = string.Empty;

    public DateTimeOffset Created { get; set; }

    public DateTimeOffset? Resolved { get; set; }

    public DateTimeOffset Expires { get; set; }

    // OIDC-007: session identifier (sid) of the session this grant was created
    // for, so the sid stays stable across refreshes. Nullable: pre-existing
    // rows have no value.
    public string? SessionId { get; set; }

    public virtual OutbackClient? Client { get; set; }
}
