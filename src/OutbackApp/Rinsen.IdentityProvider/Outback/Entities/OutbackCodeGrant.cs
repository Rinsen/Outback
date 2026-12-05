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

    // OIDC-005: authentication methods used in the last end-user
    // authentication (space-separated, e.g. "pwd otp"), captured at login.
    // Nullable: pre-existing rows have no value.
    public string? Amr { get; set; }

    // OIDC-007: session identifier (sid), generated at login and stable for
    // the lifetime of the session. Nullable: pre-existing rows have no value.
    public string? SessionId { get; set; }

    // OIDC-008: Authentication Context Class reached by the last end-user
    // authentication (e.g. "0" = password, "1" = password + 2FA), captured at
    // login. Nullable: pre-existing rows have no value.
    public string? Acr { get; set; }

    // OIDC-009: the raw claims parameter (OIDC Core §5.5) requested in the
    // authorization request — a JSON object of claim names, each possibly
    // marked essential. Nullable: pre-existing rows have no value.
    public string? Claims { get; set; }

    public virtual OutbackClient? Client { get; set; }
}
