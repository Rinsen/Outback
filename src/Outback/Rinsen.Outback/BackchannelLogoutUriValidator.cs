using System;
using System.Net;
using System.Net.Sockets;

namespace Rinsen.Outback;

/// <summary>
/// OIDC-011: validates a <c>backchannel_logout_uri</c> before it is registered
/// for a client or used as an outbound notification target (OIDC Back-Channel
/// Logout 1.0).
/// </summary>
/// <remarks>
/// The OpenID Provider makes an outbound HTTP POST to each registered
/// <c>backchannel_logout_uri</c> when an End-User session ends. Because the
/// target is client-configured, an unvalidated value is a server-side request
/// forgery (SSRF) surface: a compromised or malicious client administrator
/// could point the provider at an internal service (for example the cloud
/// metadata endpoint at <c>169.254.169.254</c>).
///
/// The rules applied here are:
/// <list type="bullet">
///   <item>The value must be an absolute URI.</item>
///   <item>The scheme must be <c>http</c> or <c>https</c> (mirrors the
///         <c>post_logout_redirect_uri</c> validation).</item>
///   <item>The URI must include a host.</item>
///   <item>Link-local IP-literal hosts (IPv4 <c>169.254.0.0/16</c>, IPv6
///         <c>fe80::/10</c>) are rejected: these are the cloud metadata / API
///         endpoints and the canonical SSRF target. No legitimate Relying Party
///         endpoint is served from a link-local address.</item>
/// </list>
///
/// Loopback and private (RFC 1918) addresses are intentionally allowed: Outback
/// is a self-hosted identity provider and it is common for the Relying Party to
/// run on the same machine or on the local network during development. A host
/// name that resolves to a private address cannot be rejected here without a
/// DNS lookup (and would be subject to DNS rebinding anyway); operators who
/// require a stricter SSRF posture should additionally enforce egress controls
/// (for example a restricted proxy or network policy) at the network layer.
/// </remarks>
public static class BackchannelLogoutUriValidator
{
    /// <summary>
    /// Validates <paramref name="uri"/> as a safe <c>backchannel_logout_uri</c>.
    /// </summary>
    /// <param name="uri">The value to validate.</param>
    /// <param name="error">
    /// When the validation fails, a human-readable description of the problem;
    /// otherwise null.
    /// </param>
    /// <returns><c>true</c> when the URI is acceptable; otherwise <c>false</c>.</returns>
    public static bool TryValidate(string? uri, out string? error)
    {
        if (string.IsNullOrWhiteSpace(uri))
        {
            error = "must not be empty";
            return false;
        }

        if (!Uri.TryCreate(uri, UriKind.Absolute, out var absolute))
        {
            error = "must be an absolute URI";
            return false;
        }

        if (absolute.Scheme != Uri.UriSchemeHttp && absolute.Scheme != Uri.UriSchemeHttps)
        {
            error = "must use the http or https scheme";
            return false;
        }

        if (string.IsNullOrEmpty(absolute.Host))
        {
            error = "must include a host";
            return false;
        }

        if (IsLinkLocalHost(absolute))
        {
            error = "must not point at a link-local address";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>
    /// Returns true when the host is an IP literal in a link-local range (IPv4
    /// 169.254.0.0/16 or IPv6 fe80::/10).
    /// </summary>
    private static bool IsLinkLocalHost(Uri uri)
    {
        if (!IPAddress.TryParse(uri.Host, out var ip))
        {
            return false;
        }

        var bytes = ip.GetAddressBytes();

        // IPv4 link-local: 169.254.0.0/16
        if (ip.AddressFamily == AddressFamily.InterNetwork &&
            bytes[0] == 169 && bytes[1] == 254)
        {
            return true;
        }

        // IPv6 link-local: fe80::/10
        if (ip.AddressFamily == AddressFamily.InterNetworkV6 &&
            bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80)
        {
            return true;
        }

        return false;
    }
}
