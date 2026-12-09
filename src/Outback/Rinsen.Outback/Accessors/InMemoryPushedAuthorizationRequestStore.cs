using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Rinsen.Outback.Grants;

namespace Rinsen.Outback.Accessors;

/// <summary>
/// STD-001: the default in-memory implementation of
/// <see cref="IPushedAuthorizationRequestStore"/>. It is registered as a
/// singleton by <c>AddRinsenOutback</c> so the PAR endpoint resolves out of the
/// box for hosts that only use the protocol library (e.g. the SampleServer). A
/// host that uses the identity provider registers a persistent (EF)
/// implementation instead, which wins because it is registered before
/// <c>AddRinsenOutback</c> runs.
/// </summary>
/// <remarks>
/// Thread-safe: all reads and writes are guarded by a lock, and expired or
/// already-consumed requests are pruned on access.
/// </remarks>
public class InMemoryPushedAuthorizationRequestStore : IPushedAuthorizationRequestStore
{
    private readonly object _lock = new();
    private readonly Dictionary<string, PushedAuthorizationRequest> _requests = new();

    public Task SaveAsync(PushedAuthorizationRequest request)
    {
        lock (_lock)
        {
            PruneExpired();

            _requests[request.RequestUri] = request;
        }

        return Task.CompletedTask;
    }

    public Task<PushedAuthorizationRequest?> ConsumeAsync(string requestUri)
    {
        PushedAuthorizationRequest? consumed;

        lock (_lock)
        {
            PruneExpired();

            if (!_requests.TryGetValue(requestUri, out var request))
            {
                return Task.FromResult<PushedAuthorizationRequest?>(null);
            }

            // Single-use (RFC 9126 §2.1.1): a request that has already been
            // consumed is no longer honored.
            if (request.Used is not null)
            {
                return Task.FromResult<PushedAuthorizationRequest?>(null);
            }

            // Expired: no longer honored (pruned above, but guard anyway).
            if (DateTimeOffset.UtcNow > request.Expires)
            {
                return Task.FromResult<PushedAuthorizationRequest?>(null);
            }

            request.Used = DateTimeOffset.UtcNow;
            consumed = request;
        }

        return Task.FromResult<PushedAuthorizationRequest?>(consumed);
    }

    /// <summary>
    /// Removes requests that have passed their expiry. Callers must hold
    /// <see cref="_lock"/>.
    /// </summary>
    private void PruneExpired()
    {
        var now = DateTimeOffset.UtcNow;

        var expired = _requests.Where(kv => now > kv.Value.Expires).Select(kv => kv.Key).ToList();

        foreach (var key in expired)
        {
            _requests.Remove(key);
        }
    }
}
