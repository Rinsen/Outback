using System;

namespace Rinsen.IdentityProvider.Outback.Entities;

public class OutbackCodeGrant : ICreatedTimestamp
{
    public int Id { get; set; }

    public int ClientId { get; set; }

    public Guid SubjectId { get; set; }

    public string Code { get; set; } = string.Empty;

    public string CodeChallenge { get; set; } = string.Empty;

    public string CodeChallengeMethod { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public string Nonce { get; set; } = string.Empty;

    public string RedirectUri { get; set; } = string.Empty;

    public string Scope { get; set; } = string.Empty;

    public Guid FamilyId { get; set; }

    public DateTimeOffset Created { get; set; }

    public DateTimeOffset? Resolved { get; set; }

    public DateTimeOffset Expires { get; set; }

    // OIDC-004: time of the last end-user authentication, captured at login.
    // Nullable: pre-existing rows have no value.
    public DateTimeOffset? AuthTime { get; set; }

    public virtual OutbackClient? Client { get; set; }
}
