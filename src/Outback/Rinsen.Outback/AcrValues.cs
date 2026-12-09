using System;
using System.Linq;

namespace Rinsen.Outback;

/// <summary>
/// OIDC-008: the Authentication Context Class (ACR) levels supported by this
/// Authorization Server (OIDC Core §3.1.2.1, §2.5).
/// </summary>
/// <remarks>
/// The levels are ordered by increasing assurance:
/// <list type="bullet">
/// <item><c>0</c> — password authentication only.</item>
/// <item><c>1</c> — password plus two-factor authentication (TOTP).</item>
/// </list>
/// A higher level implies all lower levels. When a client requests several
/// <c>acr_values</c>, the Authorization Server SHOULD aim for the highest level
/// it can achieve (OIDC Core §3.1.2.1).
/// </remarks>
public static class AcrValues
{
    /// <summary>Level 0: password authentication only.</summary>
    public const string Level0 = "0";

    /// <summary>Level 1: password plus two-factor authentication (TOTP).</summary>
    public const string Level1 = "1";

    private static readonly string[] Known = { Level0, Level1 };

    /// <summary>
    /// True when <paramref name="value"/> is a known ACR level.
    /// </summary>
    public static bool IsKnown(string value)
    {
        return Known.Contains(value);
    }

    /// <summary>
    /// The numeric level of a known ACR value, or -1 when the value is unknown
    /// (or null/empty).
    /// </summary>
    public static int Level(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return -1;
        }

        return value switch
        {
            Level0 => 0,
            Level1 => 1,
            _ => -1
        };
    }

    /// <summary>
    /// True when every value in the space-delimited <c>acr_values</c> list is a
    /// known ACR level. An empty/null list is valid (no ACR requirement).
    /// </summary>
    public static bool AllKnown(string? acrValues)
    {
        if (string.IsNullOrWhiteSpace(acrValues))
        {
            return true;
        }

        return acrValues.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(IsKnown);
    }

    /// <summary>
    /// The highest level among the space-delimited <c>acr_values</c>, or -1 when
    /// none is supplied. The Authorization Server SHOULD aim for the highest
    /// level it can achieve (OIDC Core §3.1.2.1).
    /// </summary>
    public static int RequestedLevel(string? acrValues)
    {
        if (string.IsNullOrWhiteSpace(acrValues))
        {
            return -1;
        }

        int level = -1;

        foreach (var value in acrValues.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var l = Level(value);
            if (l > level)
            {
                level = l;
            }
        }

        return level;
    }

    /// <summary>
    /// True when the session's achieved ACR (<paramref name="sessionAcr"/>)
    /// meets (is at least) the requested level (<paramref name="requestedAcr"/>).
    /// A request with no ACR requirement is always met.
    /// </summary>
    public static bool Meets(string? sessionAcr, string? requestedAcr)
    {
        var requested = RequestedLevel(requestedAcr);

        if (requested < 0)
        {
            return true;
        }

        return Level(sessionAcr) >= requested;
    }
}
