using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Rinsen.IdentityProvider.Exceptions;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Rinsen.IdentityProvider;

/// <summary>
/// Lists and revokes the activity tied to a single user (sessions and grants).
/// Sessions are revoked through <see cref="ISessionStorage"/> after an
/// ownership check; grants are revoked directly against <see cref="OutbackDbContext"/>
/// following the same "set Resolved" pattern used by <c>GrantAccessor</c>.
/// No secret material (serialized tickets, raw codes/tokens) is ever returned.
/// </summary>
public class UserActivityService : IUserActivityService
{
    /// <summary>Grant kind: authorization code.</summary>
    public const string KindCode = "code";

    /// <summary>Grant kind: refresh token.</summary>
    public const string KindRefreshToken = "refresh_token";

    /// <summary>Grant kind: device authorization.</summary>
    public const string KindDevice = "device";

    /// <summary>Grant kind: persisted grant.</summary>
    public const string KindPersisted = "persisted";

    private readonly IIdentityStorage _identityStorage;
    private readonly ISessionStorage _sessionStorage;
    private readonly OutbackDbContext _outbackDbContext;
    private readonly ILogger<UserActivityService> _log;
    private readonly IBackchannelLogoutNotifier? _backchannelLogoutNotifier;

    public UserActivityService(IIdentityStorage identityStorage,
        ISessionStorage sessionStorage,
        OutbackDbContext outbackDbContext,
        ILogger<UserActivityService> log,
        IBackchannelLogoutNotifier? backchannelLogoutNotifier = null)
    {
        _identityStorage = identityStorage;
        _sessionStorage = sessionStorage;
        _outbackDbContext = outbackDbContext;
        _log = log;
        _backchannelLogoutNotifier = backchannelLogoutNotifier;
    }

    // ---- Sessions ----

    public async Task<List<Session>> GetActiveSessionsAsync(Guid identityId)
    {
        await EnsureUserExistsAsync(identityId);

        // includeDeleted defaults to false, so only active sessions are returned.
        var sessions = (await _sessionStorage.GetAsync(identityId)).ToList();

        return sessions.OrderByDescending(m => m.Created).ToList();
    }

    public async Task RevokeSessionAsync(Guid identityId, string sessionId)
    {
        await EnsureUserExistsAsync(identityId);

        var session = await _sessionStorage.GetAsync(sessionId);

        // A null result (not found or already deleted) and a session owned by
        // another user are indistinguishable on purpose: the API must not
        // reveal whether a session exists for a different identity.
        if (session is null || session.IdentityId != identityId)
        {
            throw new ActivityItemNotFoundException($"Session {sessionId} not found for user {identityId}");
        }

        await _sessionStorage.DeleteAsync(sessionId);

        // OIDC-011: the session is ending; notify the Relying Parties (clients
        // with a backchannel_logout_uri) so they can tear down their own sessions.
        await NotifyBackchannelLogoutAsync(identityId, sessionId);

        _log.LogInformation("Session {SessionId} revoked for user {IdentityId}", sessionId, identityId);
    }

    public async Task RevokeAllSessionsAsync(Guid identityId)
    {
        await EnsureUserExistsAsync(identityId);

        var sessions = (await _sessionStorage.GetAsync(identityId)).ToList();

        foreach (var session in sessions)
        {
            await _sessionStorage.DeleteAsync(session.SessionId);
        }

        // OIDC-011: each session is ending; notify the Relying Parties (clients
        // with a backchannel_logout_uri) so they can tear down their own sessions.
        foreach (var session in sessions)
        {
            await NotifyBackchannelLogoutAsync(identityId, session.SessionId);
        }

        _log.LogInformation("All {Count} session(s) revoked for user {IdentityId}", sessions.Count, identityId);
    }

    // ---- Grants ----

    public async Task<List<UserGrant>> GetActiveGrantsAsync(Guid identityId)
    {
        await EnsureUserExistsAsync(identityId);

        var grants = new List<UserGrant>();

        var codeGrants = await _outbackDbContext.CodeGrants
            .Include(m => m.Client)
            .Where(m => m.SubjectId == identityId && m.Resolved == null)
            .ToListAsync();
        foreach (var g in codeGrants)
        {
            grants.Add(new UserGrant
            {
                Kind = KindCode,
                GrantId = g.Id,
                ClientId = g.ClientId,
                ClientName = g.Client?.Name ?? string.Empty,
                Scope = g.Scope,
                Created = g.Created,
                Expires = g.Expires,
            });
        }

        var refreshGrants = await _outbackDbContext.RefreshTokenGrants
            .Include(m => m.Client)
            .Where(m => m.SubjectId == identityId && m.Resolved == null)
            .ToListAsync();
        foreach (var g in refreshGrants)
        {
            grants.Add(new UserGrant
            {
                Kind = KindRefreshToken,
                GrantId = g.Id,
                ClientId = g.ClientId,
                ClientName = g.Client?.Name ?? string.Empty,
                Scope = g.Scope,
                Created = g.Created,
                Expires = g.Expires,
            });
        }

        var deviceGrants = await _outbackDbContext.DeviceAuthorizationGrants
            .Include(m => m.Client)
            .Where(m => m.SubjectId == identityId && m.Resolved == null)
            .ToListAsync();
        foreach (var g in deviceGrants)
        {
            grants.Add(new UserGrant
            {
                Kind = KindDevice,
                GrantId = g.Id,
                ClientId = g.ClientId,
                ClientName = g.Client?.Name ?? string.Empty,
                Scope = g.Scope,
                Created = g.Created,
                // Device authorizations have no Expires column; the user-code
                // expiration is the closest equivalent for display purposes.
                Expires = g.UserCodeExpiration,
            });
        }

        var persistedGrants = await _outbackDbContext.PersistedGrants
            .Include(m => m.Client)
            .Where(m => m.SubjectId == identityId)
            .ToListAsync();
        foreach (var g in persistedGrants)
        {
            grants.Add(new UserGrant
            {
                Kind = KindPersisted,
                GrantId = g.Id,
                ClientId = g.ClientId,
                ClientName = g.Client?.Name ?? string.Empty,
                Scope = g.Scope,
                Created = g.Created,
                Expires = g.Expires,
            });
        }

        return grants.OrderByDescending(m => m.Created).ToList();
    }

    public async Task RevokeGrantAsync(Guid identityId, string kind, int grantId)
    {
        await EnsureUserExistsAsync(identityId);

        switch (kind)
        {
            case KindCode:
                await RevokeCodeGrantAsync(identityId, grantId);
                break;
            case KindRefreshToken:
                await RevokeRefreshTokenGrantAsync(identityId, grantId);
                break;
            case KindDevice:
                await RevokeDeviceGrantAsync(identityId, grantId);
                break;
            case KindPersisted:
                await RevokePersistedGrantAsync(identityId, grantId);
                break;
            default:
                throw new ArgumentException($"Unknown grant kind '{kind}'", nameof(kind));
        }
    }

    public async Task RevokeAllGrantsAsync(Guid identityId)
    {
        await EnsureUserExistsAsync(identityId);

        var now = DateTimeOffset.Now;

        var codeGrants = await _outbackDbContext.CodeGrants
            .Where(m => m.SubjectId == identityId && m.Resolved == null)
            .ToListAsync();
        foreach (var g in codeGrants)
        {
            g.Resolved = now;
        }

        var refreshGrants = await _outbackDbContext.RefreshTokenGrants
            .Where(m => m.SubjectId == identityId && m.Resolved == null)
            .ToListAsync();
        foreach (var g in refreshGrants)
        {
            g.Resolved = now;
        }

        var deviceGrants = await _outbackDbContext.DeviceAuthorizationGrants
            .Where(m => m.SubjectId == identityId && m.Resolved == null)
            .ToListAsync();
        foreach (var g in deviceGrants)
        {
            g.Resolved = now;
        }

        // Persisted grants have no Resolved column; revoke by removing the row.
        var persistedGrants = await _outbackDbContext.PersistedGrants
            .Where(m => m.SubjectId == identityId)
            .ToListAsync();
        _outbackDbContext.PersistedGrants.RemoveRange(persistedGrants);

        await _outbackDbContext.SaveChangesAsync();

        _log.LogInformation(
            "All grants revoked for user {IdentityId} (code={Code}, refresh={Refresh}, device={Device}, persisted={Persisted})",
            identityId, codeGrants.Count, refreshGrants.Count, deviceGrants.Count, persistedGrants.Count);
    }

    // ---- Private helpers ----

    private async Task RevokeCodeGrantAsync(Guid identityId, int grantId)
    {
        var grant = await _outbackDbContext.CodeGrants
            .Include(m => m.Client)
            .SingleOrDefaultAsync(m => m.Id == grantId && m.SubjectId == identityId);

        if (grant is null)
        {
            throw new ActivityItemNotFoundException($"Code grant {grantId} not found for user {identityId}");
        }

        grant.Resolved = DateTimeOffset.Now;
        await _outbackDbContext.SaveChangesAsync();

        _log.LogInformation("Code grant {GrantId} revoked for user {IdentityId}", grantId, identityId);
    }

    private async Task RevokeRefreshTokenGrantAsync(Guid identityId, int grantId)
    {
        var grant = await _outbackDbContext.RefreshTokenGrants
            .Include(m => m.Client)
            .SingleOrDefaultAsync(m => m.Id == grantId && m.SubjectId == identityId);

        if (grant is null)
        {
            throw new ActivityItemNotFoundException($"Refresh token grant {grantId} not found for user {identityId}");
        }

        grant.Resolved = DateTimeOffset.Now;
        await _outbackDbContext.SaveChangesAsync();

        _log.LogInformation("Refresh token grant {GrantId} revoked for user {IdentityId}", grantId, identityId);
    }

    private async Task RevokeDeviceGrantAsync(Guid identityId, int grantId)
    {
        var grant = await _outbackDbContext.DeviceAuthorizationGrants
            .Include(m => m.Client)
            .SingleOrDefaultAsync(m => m.Id == grantId && m.SubjectId == identityId);

        if (grant is null)
        {
            throw new ActivityItemNotFoundException($"Device authorization grant {grantId} not found for user {identityId}");
        }

        grant.Resolved = DateTimeOffset.Now;
        await _outbackDbContext.SaveChangesAsync();

        _log.LogInformation("Device authorization grant {GrantId} revoked for user {IdentityId}", grantId, identityId);
    }

    private async Task RevokePersistedGrantAsync(Guid identityId, int grantId)
    {
        var grant = await _outbackDbContext.PersistedGrants
            .Include(m => m.Client)
            .SingleOrDefaultAsync(m => m.Id == grantId && m.SubjectId == identityId);

        if (grant is null)
        {
            throw new ActivityItemNotFoundException($"Persisted grant {grantId} not found for user {identityId}");
        }

        _outbackDbContext.PersistedGrants.Remove(grant);
        await _outbackDbContext.SaveChangesAsync();

        _log.LogInformation("Persisted grant {GrantId} revoked for user {IdentityId}", grantId, identityId);
    }

    /// <summary>
    /// OIDC-011: asks the back-channel logout notifier (if registered) to notify
    /// the Relying Parties that the End-User's session is ending. Any failure is
    /// logged and never prevents the revocation.
    /// </summary>
    private async Task NotifyBackchannelLogoutAsync(Guid identityId, string? sessionId)
    {
        if (_backchannelLogoutNotifier is null)
        {
            return;
        }

        try
        {
            await _backchannelLogoutNotifier.NotifySessionEndedAsync(identityId.ToString(), sessionId);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Back-channel logout notification for user {IdentityId} failed", identityId);
        }
    }

    private async Task EnsureUserExistsAsync(Guid identityId)
    {
        var identity = await _identityStorage.TryGetAsync(identityId);

        // A soft-deleted user is treated as not found for every operation
        // (mirrors UserService.GetIdentityOrThrow).
        if (identity is null || identity.Deleted is not null)
        {
            throw new UserNotFoundException($"User {identityId} not found");
        }
    }
}
