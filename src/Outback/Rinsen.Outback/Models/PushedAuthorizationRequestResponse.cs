using System.Text.Json.Serialization;

namespace Rinsen.Outback.Models;

/// <summary>
/// STD-001: the response of the Pushed Authorization Request endpoint
/// (RFC 9126 §2.1.1). It carries the single-use <c>request_uri</c> the client
/// presents to the authorize endpoint, and the lifetime of the request in
/// seconds.
/// </summary>
public class PushedAuthorizationRequestResponse
{
    /// <summary>
    /// REQUIRED. A unique, single-use URI that references the stored
    /// authorization request (RFC 9126 §2.1.1).
    /// </summary>
    [JsonPropertyName("request_uri")]
    public string RequestUri { get; set; } = string.Empty;

    /// <summary>
    /// REQUIRED. The lifetime of the request in seconds (SHOULD be ≤ 60).
    /// </summary>
    [JsonPropertyName("expires_in")]
    public int ExpiresIn { get; set; }
}
