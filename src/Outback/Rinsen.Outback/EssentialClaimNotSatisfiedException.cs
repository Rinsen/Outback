using System;

namespace Rinsen.Outback;

/// <summary>
/// OIDC-009: thrown when an <c>essential</c> claim requested in the
/// <c>claims</c> parameter (OIDC Core §5.5) cannot be satisfied by the
/// Authorization Server. The token endpoint converts it to an
/// <c>invalid_request</c> error.
/// </summary>
public class EssentialClaimNotSatisfiedException : Exception
{
    /// <summary>
    /// The name of the claim that could not be satisfied.
    /// </summary>
    public string ClaimName { get; }

    public EssentialClaimNotSatisfiedException(string claimName)
        : base($"The essential claim '{claimName}' cannot be satisfied")
    {
        ClaimName = claimName;
    }
}
