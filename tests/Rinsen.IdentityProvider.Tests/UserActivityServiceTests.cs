using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rinsen.IdentityProvider.Exceptions;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback;
using Xunit;

namespace Rinsen.IdentityProvider.Tests;

/// <summary>
/// Tests for <see cref="UserActivityService"/>: per-user session and grant
/// listing, ownership-checked revocation, and user-not-found handling.
/// Uses InMemory EF for the grants and in-memory fakes for the session and
/// identity storages.
/// </summary>
public class UserActivityServiceTests
{
    // ---- In-memory fakes ----

    private sealed class FakeIdentityStorage : IIdentityStorage
    {
        private readonly Dictionary<Guid, Identity> _identities = new();

        public void Add(Identity identity) => _identities[identity.IdentityId] = identity;

        public Task CreateAsync(Identity identity) => Task.CompletedTask;
        public Task<Identity> GetAsync(Guid identityId) => Task.FromResult(_identities[identityId]);
        public Task<Identity?> TryGetAsync(Guid identityId) => Task.FromResult(_identities.TryGetValue(identityId, out var i) ? i : null);
        public Task<List<Identity>> GetAllAsync() => Task.FromResult(_identities.Values.ToList());
        public Task<int> CountAsync() => Task.FromResult(_identities.Values.Count(m => m.Deleted is null));
        public Task UpdateAsync(Identity identity) => Task.CompletedTask;
        public Task DeleteAsync(Identity identity) => Task.CompletedTask;
    }

    private sealed class FakeSessionStorage : ISessionStorage
    {
        private readonly List<Session> _sessions = new();

        public List<Session> Sessions => _sessions;

        public Task CreateAsync(Session session)
        {
            _sessions.Add(session);
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string sessionId)
        {
            var session = _sessions.FirstOrDefault(m => m.SessionId == sessionId);
            if (session is not null)
            {
                session.Deleted = DateTimeOffset.Now;
            }
            return Task.CompletedTask;
        }

        public Task<IEnumerable<Session>> GetAsync(Guid identityId, bool includeDeleted = false)
        {
            var result = _sessions
                .Where(m => m.IdentityId == identityId && (includeDeleted || m.Deleted is null))
                .ToList();
            return Task.FromResult<IEnumerable<Session>>(result);
        }

        public Task<Session?> GetAsync(string sessionId, bool includeDeleted = false)
        {
            var session = _sessions.FirstOrDefault(m => m.SessionId == sessionId && (includeDeleted || m.Deleted is null));
            return Task.FromResult(session);
        }

        public Task UpdateAsync(Session session) => Task.CompletedTask;
    }

    private sealed class CapturingBackchannelLogoutNotifier : IBackchannelLogoutNotifier
    {
        public List<(string SubjectId, string? SessionId)> Calls { get; } = new();

        public Task NotifySessionEndedAsync(string subjectId, string? sessionId, CancellationToken cancellationToken = default)
        {
            Calls.Add((subjectId, sessionId));
            return Task.CompletedTask;
        }
    }

    private sealed class ThrowingBackchannelLogoutNotifier : IBackchannelLogoutNotifier
    {
        public Task NotifySessionEndedAsync(string subjectId, string? sessionId, CancellationToken cancellationToken = default)
        {
            throw new InvalidOperationException("simulated back-channel logout failure");
        }
    }

    // ---- Helpers ----

    private static (UserActivityService service, OutbackDbContext context, FakeIdentityStorage identities, FakeSessionStorage sessions) CreateService(IBackchannelLogoutNotifier? notifier = null)
    {
        var options = new DbContextOptionsBuilder<OutbackDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        var context = new OutbackDbContext(options);
        var identities = new FakeIdentityStorage();
        var sessions = new FakeSessionStorage();

        var service = new UserActivityService(identities, sessions, context, NullLogger<UserActivityService>.Instance, notifier);

        return (service, context, identities, sessions);
    }

    private static Identity CreateIdentity(Guid identityId)
    {
        return new Identity
        {
            IdentityId = identityId,
            GivenName = "Test",
            Surname = "User",
            Email = "test@example.com",
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        };
    }

    private static OutbackClient CreateClient(int id, string clientId, string name)
    {
        return new OutbackClient
        {
            Id = id,
            ClientId = clientId,
            Name = name,
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
        };
    }

    private static Session CreateSession(string sessionId, Guid identityId, DateTimeOffset? deleted = null)
    {
        return new Session
        {
            SessionId = sessionId,
            IdentityId = identityId,
            IpAddress = "1.2.3.4",
            UserAgent = "test-agent",
            Created = DateTimeOffset.UtcNow,
            Updated = DateTimeOffset.UtcNow,
            Deleted = deleted,
            Expires = DateTimeOffset.UtcNow.AddDays(1),
        };
    }

    // ---- Session tests ----

    [Fact]
    public async Task GetActiveSessionsAsync_ReturnsOnlyActiveSessionsForUser()
    {
        var (service, _, identities, sessions) = CreateService();
        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        sessions.Sessions.Add(CreateSession("active", userId));
        sessions.Sessions.Add(CreateSession("deleted", userId, deleted: DateTimeOffset.UtcNow));
        sessions.Sessions.Add(CreateSession("other", otherUserId));

        var result = await service.GetActiveSessionsAsync(userId);

        Assert.Single(result);
        Assert.Equal("active", result[0].SessionId);
    }

    [Fact]
    public async Task RevokeSessionAsync_OwnedSession_DeletesIt()
    {
        var (service, _, identities, sessions) = CreateService();
        var userId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        var session = CreateSession("s1", userId);
        sessions.Sessions.Add(session);

        await service.RevokeSessionAsync(userId, "s1");

        Assert.NotNull(session.Deleted);
    }

    [Fact]
    public async Task RevokeSessionAsync_SessionOwnedByOtherUser_Throws()
    {
        var (service, _, identities, sessions) = CreateService();
        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        var session = CreateSession("s1", otherUserId);
        sessions.Sessions.Add(session);

        await Assert.ThrowsAsync<ActivityItemNotFoundException>(() => service.RevokeSessionAsync(userId, "s1"));

        // The other user's session must be untouched.
        Assert.Null(session.Deleted);
    }

    [Fact]
    public async Task RevokeSessionAsync_SessionNotFound_Throws()
    {
        var (service, _, identities, _) = CreateService();
        var userId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));

        await Assert.ThrowsAsync<ActivityItemNotFoundException>(() => service.RevokeSessionAsync(userId, "missing"));
    }

    [Fact]
    public async Task RevokeAllSessionsAsync_DeletesAllActiveSessionsForUser()
    {
        var (service, _, identities, sessions) = CreateService();
        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        var a = CreateSession("a", userId);
        var b = CreateSession("b", userId);
        var c = CreateSession("c", otherUserId);
        sessions.Sessions.Add(a);
        sessions.Sessions.Add(b);
        sessions.Sessions.Add(c);

        await service.RevokeAllSessionsAsync(userId);

        Assert.NotNull(a.Deleted);
        Assert.NotNull(b.Deleted);
        Assert.Null(c.Deleted);
    }

    [Fact]
    public async Task GetActiveSessionsAsync_UserNotFound_Throws()
    {
        var (service, _, _, _) = CreateService();
        var userId = Guid.NewGuid();

        await Assert.ThrowsAsync<UserNotFoundException>(() => service.GetActiveSessionsAsync(userId));
    }

    // ---- OIDC-011: back-channel logout on session revocation ----

    [Fact]
    public async Task RevokeSessionAsync_OwnedSession_TriggersBackchannelLogoutNotifier()
    {
        // Arrange
        var notifier = new CapturingBackchannelLogoutNotifier();
        var (service, _, identities, sessions) = CreateService(notifier);
        var userId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        sessions.Sessions.Add(CreateSession("s1", userId));

        // Act
        await service.RevokeSessionAsync(userId, "s1");

        // Assert: the notifier was called with the subject (the identity id) and the session id
        var call = Assert.Single(notifier.Calls);
        Assert.Equal(userId.ToString(), call.SubjectId);
        Assert.Equal("s1", call.SessionId);
    }

    [Fact]
    public async Task RevokeAllSessionsAsync_TriggersBackchannelLogoutNotifierPerSession()
    {
        // Arrange
        var notifier = new CapturingBackchannelLogoutNotifier();
        var (service, _, identities, sessions) = CreateService(notifier);
        var userId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        sessions.Sessions.Add(CreateSession("a", userId));
        sessions.Sessions.Add(CreateSession("b", userId));

        // Act
        await service.RevokeAllSessionsAsync(userId);

        // Assert: one notification per revoked session, each carrying its own session id
        Assert.Equal(2, notifier.Calls.Count);
        var sessionIds = notifier.Calls.Select(m => m.SessionId).OrderBy(m => m, StringComparer.Ordinal).ToArray();
        Assert.Equal(new[] { "a", "b" }, sessionIds);
        Assert.All(notifier.Calls, m => Assert.Equal(userId.ToString(), m.SubjectId));
    }

    [Fact]
    public async Task RevokeSessionAsync_NotifierThrows_RevocationStillSucceeds()
    {
        // Arrange: a notifier that throws (e.g. an outbound failure) must not break the revocation
        var (service, _, identities, sessions) = CreateService(new ThrowingBackchannelLogoutNotifier());
        var userId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        var session = CreateSession("s1", userId);
        sessions.Sessions.Add(session);

        // Act + Assert: the session is still revoked even though the notifier threw
        await service.RevokeSessionAsync(userId, "s1");
        Assert.NotNull(session.Deleted);
    }

    // ---- Grant listing tests ----

    [Fact]
    public async Task GetActiveGrantsAsync_ReturnsActiveGrantsAcrossKinds()
    {
        var (service, context, identities, _) = CreateService();
        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));

        context.Clients.Add(CreateClient(1, "client-1", "Client One"));

        // Active code grant.
        context.CodeGrants.Add(new OutbackCodeGrant
        {
            ClientId = 1,
            SubjectId = userId,
            Code = "code-secret",
            Scope = "openid",
            Created = DateTimeOffset.UtcNow,
            Expires = DateTimeOffset.UtcNow.AddHours(1),
        });

        // Resolved code grant (must be excluded).
        context.CodeGrants.Add(new OutbackCodeGrant
        {
            ClientId = 1,
            SubjectId = userId,
            Code = "code-secret-resolved",
            Scope = "openid",
            Created = DateTimeOffset.UtcNow,
            Expires = DateTimeOffset.UtcNow.AddHours(1),
            Resolved = DateTimeOffset.UtcNow,
        });

        // Active refresh token grant.
        context.RefreshTokenGrants.Add(new OutbackRefreshTokenGrant
        {
            ClientId = 1,
            SubjectId = userId,
            RefreshToken = "refresh-secret",
            Scope = "openid",
            Created = DateTimeOffset.UtcNow,
            Expires = DateTimeOffset.UtcNow.AddDays(1),
        });

        // Active device authorization grant.
        context.DeviceAuthorizationGrants.Add(new OutbackDeviceAuthorizationGrant
        {
            ClientId = 1,
            SubjectId = userId,
            DeviceCode = "device-secret",
            UserCode = "user-code",
            Scope = "openid",
            UserCodeExpiration = DateTimeOffset.UtcNow.AddHours(1),
            Created = DateTimeOffset.UtcNow,
        });

        // Active persisted grant.
        context.PersistedGrants.Add(new OutbackPersistedGrant
        {
            ClientId = 1,
            SubjectId = userId,
            Scope = "openid",
            Created = DateTimeOffset.UtcNow,
            Expires = DateTimeOffset.UtcNow.AddDays(30),
        });

        // Another user's code grant (must be excluded).
        context.CodeGrants.Add(new OutbackCodeGrant
        {
            ClientId = 1,
            SubjectId = otherUserId,
            Code = "other-code",
            Scope = "openid",
            Created = DateTimeOffset.UtcNow,
            Expires = DateTimeOffset.UtcNow.AddHours(1),
        });

        await context.SaveChangesAsync();

        var result = await service.GetActiveGrantsAsync(userId);

        Assert.Equal(4, result.Count);
        Assert.Contains(result, m => m.Kind == UserActivityService.KindCode);
        Assert.Contains(result, m => m.Kind == UserActivityService.KindRefreshToken);
        Assert.Contains(result, m => m.Kind == UserActivityService.KindDevice);
        Assert.Contains(result, m => m.Kind == UserActivityService.KindPersisted);

        // No secret material may leak into the returned data.
        var serialized = JsonSerializer.Serialize(result);
        Assert.DoesNotContain("code-secret", serialized);
        Assert.DoesNotContain("refresh-secret", serialized);
        Assert.DoesNotContain("device-secret", serialized);

        // The client name must be populated from the related client.
        Assert.All(result, m => Assert.Equal("Client One", m.ClientName));
    }

    [Fact]
    public async Task GetActiveGrantsAsync_UserNotFound_Throws()
    {
        var (service, _, _, _) = CreateService();
        var userId = Guid.NewGuid();

        await Assert.ThrowsAsync<UserNotFoundException>(() => service.GetActiveGrantsAsync(userId));
    }

    // ---- Grant revocation tests ----

    [Fact]
    public async Task RevokeGrantAsync_CodeGrant_SetsResolved()
    {
        var (service, context, identities, _) = CreateService();
        var userId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        context.Clients.Add(CreateClient(1, "client-1", "Client One"));

        var grant = new OutbackCodeGrant
        {
            ClientId = 1,
            SubjectId = userId,
            Code = "code-secret",
            Scope = "openid",
            Created = DateTimeOffset.UtcNow,
            Expires = DateTimeOffset.UtcNow.AddHours(1),
        };
        context.CodeGrants.Add(grant);
        await context.SaveChangesAsync();

        await service.RevokeGrantAsync(userId, UserActivityService.KindCode, grant.Id);

        Assert.NotNull(grant.Resolved);
    }

    [Fact]
    public async Task RevokeGrantAsync_RefreshTokenGrant_SetsResolved()
    {
        var (service, context, identities, _) = CreateService();
        var userId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        context.Clients.Add(CreateClient(1, "client-1", "Client One"));

        var grant = new OutbackRefreshTokenGrant
        {
            ClientId = 1,
            SubjectId = userId,
            RefreshToken = "refresh-secret",
            Scope = "openid",
            Created = DateTimeOffset.UtcNow,
            Expires = DateTimeOffset.UtcNow.AddDays(1),
        };
        context.RefreshTokenGrants.Add(grant);
        await context.SaveChangesAsync();

        await service.RevokeGrantAsync(userId, UserActivityService.KindRefreshToken, grant.Id);

        Assert.NotNull(grant.Resolved);
    }

    [Fact]
    public async Task RevokeGrantAsync_DeviceGrant_SetsResolved()
    {
        var (service, context, identities, _) = CreateService();
        var userId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        context.Clients.Add(CreateClient(1, "client-1", "Client One"));

        var grant = new OutbackDeviceAuthorizationGrant
        {
            ClientId = 1,
            SubjectId = userId,
            DeviceCode = "device-secret",
            UserCode = "user-code",
            Scope = "openid",
            UserCodeExpiration = DateTimeOffset.UtcNow.AddHours(1),
            Created = DateTimeOffset.UtcNow,
        };
        context.DeviceAuthorizationGrants.Add(grant);
        await context.SaveChangesAsync();

        await service.RevokeGrantAsync(userId, UserActivityService.KindDevice, grant.Id);

        Assert.NotNull(grant.Resolved);
    }

    [Fact]
    public async Task RevokeGrantAsync_PersistedGrant_DeletesRow()
    {
        var (service, context, identities, _) = CreateService();
        var userId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        context.Clients.Add(CreateClient(1, "client-1", "Client One"));

        var grant = new OutbackPersistedGrant
        {
            ClientId = 1,
            SubjectId = userId,
            Scope = "openid",
            Created = DateTimeOffset.UtcNow,
            Expires = DateTimeOffset.UtcNow.AddDays(30),
        };
        context.PersistedGrants.Add(grant);
        await context.SaveChangesAsync();

        await service.RevokeGrantAsync(userId, UserActivityService.KindPersisted, grant.Id);

        Assert.Empty(await context.PersistedGrants.ToListAsync());
    }

    [Fact]
    public async Task RevokeGrantAsync_GrantOwnedByOtherUser_Throws()
    {
        var (service, context, identities, _) = CreateService();
        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        context.Clients.Add(CreateClient(1, "client-1", "Client One"));

        var grant = new OutbackCodeGrant
        {
            ClientId = 1,
            SubjectId = otherUserId,
            Code = "code-secret",
            Scope = "openid",
            Created = DateTimeOffset.UtcNow,
            Expires = DateTimeOffset.UtcNow.AddHours(1),
        };
        context.CodeGrants.Add(grant);
        await context.SaveChangesAsync();

        await Assert.ThrowsAsync<ActivityItemNotFoundException>(() => service.RevokeGrantAsync(userId, UserActivityService.KindCode, grant.Id));

        // The other user's grant must be untouched.
        Assert.Null(grant.Resolved);
    }

    [Fact]
    public async Task RevokeGrantAsync_UnknownKind_Throws()
    {
        var (service, _, identities, _) = CreateService();
        var userId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));

        await Assert.ThrowsAsync<ArgumentException>(() => service.RevokeGrantAsync(userId, "bogus", 1));
    }

    [Fact]
    public async Task RevokeGrantAsync_UserNotFound_Throws()
    {
        var (service, _, _, _) = CreateService();
        var userId = Guid.NewGuid();

        await Assert.ThrowsAsync<UserNotFoundException>(() => service.RevokeGrantAsync(userId, UserActivityService.KindCode, 1));
    }

    [Fact]
    public async Task RevokeAllGrantsAsync_RevokesAllActiveGrantsForUser()
    {
        var (service, context, identities, _) = CreateService();
        var userId = Guid.NewGuid();
        var otherUserId = Guid.NewGuid();

        identities.Add(CreateIdentity(userId));
        context.Clients.Add(CreateClient(1, "client-1", "Client One"));

        var codeGrant = new OutbackCodeGrant { ClientId = 1, SubjectId = userId, Code = "c1", Scope = "openid", Created = DateTimeOffset.UtcNow, Expires = DateTimeOffset.UtcNow.AddHours(1) };
        var refreshGrant = new OutbackRefreshTokenGrant { ClientId = 1, SubjectId = userId, RefreshToken = "r1", Scope = "openid", Created = DateTimeOffset.UtcNow, Expires = DateTimeOffset.UtcNow.AddDays(1) };
        var deviceGrant = new OutbackDeviceAuthorizationGrant { ClientId = 1, SubjectId = userId, DeviceCode = "d1", UserCode = "uc", Scope = "openid", UserCodeExpiration = DateTimeOffset.UtcNow.AddHours(1), Created = DateTimeOffset.UtcNow };
        var persistedGrant = new OutbackPersistedGrant { ClientId = 1, SubjectId = userId, Scope = "openid", Created = DateTimeOffset.UtcNow, Expires = DateTimeOffset.UtcNow.AddDays(30) };

        // Another user's grants (must not be touched).
        var otherCodeGrant = new OutbackCodeGrant { ClientId = 1, SubjectId = otherUserId, Code = "c2", Scope = "openid", Created = DateTimeOffset.UtcNow, Expires = DateTimeOffset.UtcNow.AddHours(1) };
        var otherPersistedGrant = new OutbackPersistedGrant { ClientId = 1, SubjectId = otherUserId, Scope = "openid", Created = DateTimeOffset.UtcNow, Expires = DateTimeOffset.UtcNow.AddDays(30) };

        context.CodeGrants.Add(codeGrant);
        context.RefreshTokenGrants.Add(refreshGrant);
        context.DeviceAuthorizationGrants.Add(deviceGrant);
        context.PersistedGrants.Add(persistedGrant);
        context.CodeGrants.Add(otherCodeGrant);
        context.PersistedGrants.Add(otherPersistedGrant);
        await context.SaveChangesAsync();

        await service.RevokeAllGrantsAsync(userId);

        Assert.NotNull(codeGrant.Resolved);
        Assert.NotNull(refreshGrant.Resolved);
        Assert.NotNull(deviceGrant.Resolved);
        Assert.Null(await context.PersistedGrants.FindAsync(persistedGrant.Id));

        // The other user's grants must be untouched.
        Assert.Null(otherCodeGrant.Resolved);
        Assert.NotNull(await context.PersistedGrants.FindAsync(otherPersistedGrant.Id));
    }
}
