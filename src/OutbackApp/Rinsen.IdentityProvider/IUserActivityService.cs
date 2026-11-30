using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Rinsen.IdentityProvider;

/// <summary>
/// Lists and revokes the activity tied to a single user: their active
/// sessions and their active grants (authorization codes, refresh tokens,
/// device authorizations, persisted grants). Every operation is scoped to
/// the supplied identity id and verifies ownership before acting.
/// </summary>
public interface IUserActivityService
{
    /// <summary>
    /// Returns the user's active (non-deleted) sessions, most recent first.
    /// </summary>
    Task<List<Session>> GetActiveSessionsAsync(Guid identityId);

    /// <summary>
    /// Revokes a single session after verifying it belongs to the user.
    /// </summary>
    Task RevokeSessionAsync(Guid identityId, string sessionId);

    /// <summary>
    /// Revokes all of the user's active sessions.
    /// </summary>
    Task RevokeAllSessionsAsync(Guid identityId);

    /// <summary>
    /// Returns the user's active grants across all four kinds, most recent
    /// first. Each entry carries a <see cref="UserGrant.Kind"/> discriminator.
    /// </summary>
    Task<List<UserGrant>> GetActiveGrantsAsync(Guid identityId);

    /// <summary>
    /// Revokes a single grant of the given kind after verifying it belongs to
    /// the user. Kinds: "code", "refresh_token", "device", "persisted".
    /// </summary>
    Task RevokeGrantAsync(Guid identityId, string kind, int grantId);

    /// <summary>
    /// Revokes all of the user's active grants across all four kinds.
    /// </summary>
    Task RevokeAllGrantsAsync(Guid identityId);
}
