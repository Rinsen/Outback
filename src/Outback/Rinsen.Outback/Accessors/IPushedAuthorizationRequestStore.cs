using System.Threading.Tasks;
using Rinsen.Outback.Grants;

namespace Rinsen.Outback.Accessors;

/// <summary>
/// STD-001: storage for Pushed Authorization Requests (RFC 9126). A host
/// (identity provider) registers a persistent implementation; the protocol
/// library provides an in-memory default so the endpoint resolves out of the box.
/// </summary>
public interface IPushedAuthorizationRequestStore
{
    /// <summary>
    /// Persists a pushed authorization request under its unique
    /// <see cref="PushedAuthorizationRequest.RequestUri"/>.
    /// </summary>
    Task SaveAsync(PushedAuthorizationRequest request);

    /// <summary>
    /// Retrieves the stored pushed authorization request and marks it as used
    /// (single-use, RFC 9126 §2.1.1). Returns the request when it exists and is
    /// not expired; null when it does not exist, is already used, or has expired.
    /// </summary>
    Task<PushedAuthorizationRequest?> ConsumeAsync(string requestUri);
}
