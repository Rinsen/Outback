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

    /// <summary>
    /// OIDC-007: the session identifier (the <c>sid</c> claim), generated at
    /// login and stable for the lifetime of the session. Carried to the ID
    /// token's <c>sid</c> claim (OIDC Core §2.5, OIDC Session Management 1.0).
    /// Empty when the session did not record one.
    /// </summary>
    public string SessionId { get; set; } = string.Empty;

    /// <summary>
    /// OIDC-008: the Authentication Context Class reached by the last end-user
    /// authentication (the <c>acr</c> claim), captured at login (e.g. "0" =
    /// password, "1" = password + 2FA). Carried to the ID token's <c>acr</c>
    /// claim (OIDC Core §2.5). Empty when the session did not record one.
    /// </summary>
    public string Acr { get; set; } = string.Empty;

    /// <summary>
    /// OIDC-009: the raw <c>claims</c> parameter (OIDC Core §5.5) requested in
    /// the authorization request — a JSON object whose keys are the claims the
    /// client wants in the ID token, each possibly marked <c>essential</c>.
    /// Used to filter the ID token's user-info claims and to enforce
    /// <c>essential</c> claims. Empty when no claims were requested.
    /// </summary>
    public string Claims { get; set; } = string.Empty;
}
