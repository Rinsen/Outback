using System.Threading;
using System.Threading.Tasks;

namespace Rinsen.Outback;

/// <summary>
/// OIDC-011: notifies Relying Parties that an End-User session has ended
/// (OIDC Back-Channel Logout 1.0). The OpenID Provider sends a signed
/// <c>logout_token</c> (JWT) to each client's registered
/// <c>backchannel_logout_uri</c> so the Relying Party can tear down its own
/// session for the End-User.
/// </summary>
/// <remarks>
/// The protocol library defines the contract; the concrete implementation
/// (which signs the token and performs the outbound POST) lives in the
/// identity provider. When no implementation is registered, a no-op default is
/// used so the authorization server still functions without back-channel logout.
/// </remarks>
public interface IBackchannelLogoutNotifier
{
    /// <summary>
    /// Notifies all Relying Parties (clients with a registered
    /// <c>backchannel_logout_uri</c>) that the session for
    /// <paramref name="subjectId"/> has ended.
    /// </summary>
    /// <param name="subjectId">
    /// The End-User's subject identifier (the <c>sub</c> claim value).
    /// </param>
    /// <param name="sessionId">
    /// The session identifier (the <c>sid</c>), or null when the session did
    /// not record one (in which case the <c>sid</c> claim is omitted from the
    /// logout token).
    /// </param>
    /// <param name="cancellationToken">A token to cancel the operation.</param>
    Task NotifySessionEndedAsync(string subjectId, string? sessionId, CancellationToken cancellationToken = default);
}
