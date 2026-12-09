using System.Threading;
using System.Threading.Tasks;

namespace Rinsen.Outback;

/// <summary>
/// OIDC-011: the default <see cref="IBackchannelLogoutNotifier"/> used when an
/// application does not register a concrete implementation. It performs no
/// notification, so the authorization server still functions for hosts that
/// do not use the identity provider's back-channel logout support.
/// </summary>
public class NoOpBackchannelLogoutNotifier : IBackchannelLogoutNotifier
{
    public Task NotifySessionEndedAsync(string subjectId, string? sessionId, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}
