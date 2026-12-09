using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Rinsen.Outback;

/// <summary>
/// OIDC-009: a parsed <c>claims</c> parameter (OIDC Core §5.5). The parameter
/// is a JSON object whose keys are claim names and whose values are Claim
/// Request objects that may carry an <c>essential</c> flag. When a claim is
/// marked <c>essential</c>, the Authorization Server MUST include it in the ID
/// token (or return an error when it cannot).
/// </summary>
/// <remarks>
/// A <c>claims</c> parameter that is a URI (a reference to a remote claims
/// document) is not supported: this Authorization Server does not fetch remote
/// documents, so such a value is reported as invalid (an
/// <c>invalid_request</c>).
/// </remarks>
public class ClaimsRequest
{
    /// <summary>
    /// True when the parameter parsed successfully (an empty parameter is valid).
    /// </summary>
    public bool IsValid { get; }

    /// <summary>
    /// The requested claims, mapped to their <c>essential</c> flag. Empty when
    /// no claims were requested.
    /// </summary>
    public IReadOnlyDictionary<string, bool> Claims { get; }

    /// <summary>
    /// True when no claims were requested.
    /// </summary>
    public bool IsEmpty => Claims.Count == 0;

    private ClaimsRequest(bool isValid, IReadOnlyDictionary<string, bool> claims)
    {
        IsValid = isValid;
        Claims = claims;
    }

    /// <summary>
    /// Parses a <c>claims</c> parameter. Returns an invalid result (not an
    /// exception) when the parameter is a URI or is not a JSON object, so the
    /// caller can return an <c>invalid_request</c>.
    /// </summary>
    public static ClaimsRequest Parse(string? claims)
    {
        if (string.IsNullOrWhiteSpace(claims))
        {
            return new ClaimsRequest(true, new Dictionary<string, bool>());
        }

        // A URI references a remote claims document, which this Authorization
        // Server does not fetch.
        if (Uri.TryCreate(claims, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return new ClaimsRequest(false, new Dictionary<string, bool>());
        }

        try
        {
            using var doc = JsonDocument.Parse(claims);

            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new ClaimsRequest(false, new Dictionary<string, bool>());
            }

            var result = new Dictionary<string, bool>();

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                result[property.Name] = IsEssential(property.Value);
            }

            return new ClaimsRequest(true, result);
        }
        catch (JsonException)
        {
            return new ClaimsRequest(false, new Dictionary<string, bool>());
        }
    }

    /// <summary>
    /// True when <paramref name="claimName"/> was requested with
    /// <c>essential: true</c>.
    /// </summary>
    public bool IsEssential(string claimName)
    {
        return Claims.TryGetValue(claimName, out var essential) && essential;
    }

    private static bool IsEssential(JsonElement value)
    {
        return value.ValueKind == JsonValueKind.Object
            && value.TryGetProperty("essential", out var essential)
            && essential.ValueKind == JsonValueKind.True;
    }
}
