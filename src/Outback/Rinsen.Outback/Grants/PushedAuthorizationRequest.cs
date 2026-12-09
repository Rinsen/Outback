using System;
using Rinsen.Outback.Models;

namespace Rinsen.Outback.Grants;

/// <summary>
/// STD-001: a stored Pushed Authorization Request (RFC 9126). The client pushes
/// the authorization-request parameters to the PAR endpoint; the Authorization
/// Server stores them under a unique, single-use <c>request_uri</c> with a short
/// lifetime. The authorize endpoint later consumes the stored request when the
/// client presents the <c>request_uri</c>.
/// </summary>
public class PushedAuthorizationRequest
{
    /// <summary>
    /// The unique, single-use <c>request_uri</c> value that identifies this
    /// pushed authorization request (RFC 9126 §2.1.1).
    /// </summary>
    public string RequestUri { get; set; } = string.Empty;

    /// <summary>
    /// The client identifier of the client that pushed the request. The
    /// <c>client_id</c> in the subsequent authorization request MUST match this
    /// value (RFC 9126 §2.2).
    /// </summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// The authorization-request parameters the client pushed (the same
    /// parameters the authorize endpoint would otherwise receive in the query
    /// string).
    /// </summary>
    public AuthorizeModel Parameters { get; set; } = new AuthorizeModel();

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
}
