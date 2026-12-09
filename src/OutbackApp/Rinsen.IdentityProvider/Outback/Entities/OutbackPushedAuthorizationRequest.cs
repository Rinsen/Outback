using System;

namespace Rinsen.IdentityProvider.Outback.Entities;

/// <summary>
/// STD-001: the persistent representation of a Pushed Authorization Request
/// (RFC 9126). The authorization-request parameters are flattened into columns
/// (mirroring <see cref="OutbackCodeGrant"/>) so the authorize endpoint can
/// reconstruct the <c>AuthorizeModel</c> when the <c>request_uri</c> is
/// presented.
/// </summary>
public class OutbackPushedAuthorizationRequest : ICreatedTimestamp
{
    public int Id { get; set; }

    /// <summary>
    /// Foreign key to <see cref="OutbackClient.Id"/> — the client that pushed
    /// the request.
    /// </summary>
    public int ClientId { get; set; }

    /// <summary>
    /// The unique, single-use <c>request_uri</c> value that identifies this
    /// pushed authorization request (RFC 9126 §2.1.1).
    /// </summary>
    public string RequestUri { get; set; } = string.Empty;

    // Flattened authorization-request parameters (RFC 9126 §2.1.1).

    public string ResponseType { get; set; } = string.Empty;

    public string Scope { get; set; } = string.Empty;

    public string RedirectUri { get; set; } = string.Empty;

    public string State { get; set; } = string.Empty;

    public string CodeChallenge { get; set; } = string.Empty;

    public string CodeChallengeMethod { get; set; } = string.Empty;

    public string Nonce { get; set; } = string.Empty;

    public string Prompt { get; set; } = string.Empty;

    public int? MaxAge { get; set; }

    public string AcrValues { get; set; } = string.Empty;

    public string Claims { get; set; } = string.Empty;

    public string ResponseMode { get; set; } = string.Empty;

    /// <summary>When the request was pushed.</summary>
    public DateTimeOffset Created { get; set; }

    /// <summary>
    /// When the request expires. A request that has passed this time is no
    /// longer honored (RFC 9126 §2.1.1: the lifetime SHOULD be ≤ 60 seconds).
    /// </summary>
    public DateTimeOffset Expires { get; set; }

    /// <summary>
    /// When the request was consumed (single-use). Null until it is consumed by
    /// the authorize endpoint.
    /// </summary>
    public DateTimeOffset? Used { get; set; }

    public virtual OutbackClient? Client { get; set; }
}
