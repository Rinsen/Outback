using System;

namespace Rinsen.Outback.Grants;

public class AuthorizationCodeGrant
{
    public string ClientId { get; set; } = string.Empty;

    public string SubjectId { get; set; } = string.Empty;

    public string Code { get; set; } = string.Empty;

    public string CodeChallenge { get; set; } = string.Empty;

    public string CodeChallengeMethod { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public string Nonce { get; set; } = string.Empty;

    public string RedirectUri { get; set; } = string.Empty;

    public string Scope { get; set; } = string.Empty;

    public Guid FamilyId { get; set; }

    public DateTimeOffset Created { get; set; }

    public DateTimeOffset Expires { get; set; }

    /// <summary>
    /// OIDC-004: the time of the last end-user authentication, captured at login.
    /// Carried to the ID token's <c>auth_time</c> claim (emitted as Unix seconds).
    /// Null when the session did not record an authentication time.
    /// </summary>
    public DateTimeOffset? AuthTime { get; set; }

    /// <summary>
    /// OIDC-005: the authentication methods used in the last end-user
    /// authentication (e.g. "pwd otp"), captured at login. Carried to the ID
    /// token's <c>amr</c> claim (emitted as a JSON array). Empty when the
    /// session did not record any method.
    /// </summary>
    public string Amr { get; set; } = string.Empty;
}
