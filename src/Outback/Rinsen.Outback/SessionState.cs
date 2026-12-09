using System;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.WebUtilities;

namespace Rinsen.Outback;

/// <summary>
/// OIDC-012: the <c>session_state</c> value (OIDC Session Management 1.0 §2.1).
/// </summary>
/// <remarks>
/// The value is opaque to the Relying Party and is used by the RP to maintain
/// the End-User's session with the OpenID Provider across tabs and navigations,
/// and to detect when the session changes. It is derived from the session
/// identifier (the <c>sid</c> claim), so it is stable for the session (the same
/// <c>sid</c> always yields the same value) and different for different
/// sessions. Hashing keeps the raw session identifier opaque to the RP.
/// </remarks>
public static class SessionState
{
    /// <summary>
    /// Creates the opaque <c>session_state</c> value for the session identified
    /// by <paramref name="sessionId"/> (the <c>sid</c>), or null when there is
    /// no session identifier.
    /// </summary>
    public static string? Create(string? sessionId)
    {
        if (string.IsNullOrEmpty(sessionId))
        {
            return null;
        }

        using var sha256 = SHA256.Create();

        return WebEncoders.Base64UrlEncode(sha256.ComputeHash(Encoding.UTF8.GetBytes(sessionId)));
    }
}
