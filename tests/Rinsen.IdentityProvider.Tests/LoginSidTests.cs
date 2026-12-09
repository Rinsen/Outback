using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Rinsen.IdentityProvider;
using Rinsen.IdentityProvider.LocalAccounts;
using Rinsen.IdentityProvider.Outback;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback.Claims;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Grants;
using Xunit;

namespace Rinsen.IdentityProvider.Tests
{
    /// <summary>
    /// OIDC-007: a successful login records a high-entropy, unique <c>sid</c>
    /// (session identifier) on the session principal, and it is stable for the
    /// lifetime of the session (a new login — a new session — gets a new
    /// <c>sid</c>). The code grant and refresh-token grant persist it so the ID
    /// token can carry <c>sid</c> (OIDC Core §2.5, OIDC Session Management 1.0).
    /// </summary>
    public class LoginSidTests
    {
        private static readonly Guid IdentityId = Guid.NewGuid();
        private const string LoginId = "sid@example.com";
        private const string ClientId = "TestClient";

        [Fact]
        public async Task LoginAsync_PrincipalContainsNonEmptySid()
        {
            // Arrange
            var (loginService, authService) = CreateLoginService(CreatePasswordOnlyAccount());

            // Act
            var result = await loginService.LoginAsync(LoginId, "correct-horse-battery-staple", "localhost", false);

            // Assert: the login succeeded and the principal carries a non-empty sid
            Assert.True(result.Succeeded);
            Assert.NotNull(result.Principal);
            var sid = result.Principal.FindFirstValue(StandardClaims.SessionId);
            Assert.False(string.IsNullOrEmpty(sid));

            // ... and the same principal was signed in through the authentication service
            Assert.NotNull(authService.LastSignedInPrincipal);
            Assert.Equal(sid, authService.LastSignedInPrincipal.FindFirstValue(StandardClaims.SessionId));
        }

        [Fact]
        public async Task LoginAsync_Twice_DifferentSidPerSession()
        {
            // Arrange
            var (loginService, _) = CreateLoginService(CreatePasswordOnlyAccount());

            // Act: two separate logins are two separate sessions
            var first = await loginService.LoginAsync(LoginId, "correct-horse-battery-staple", "localhost", false);
            var second = await loginService.LoginAsync(LoginId, "correct-horse-battery-staple", "localhost", false);

            // Assert: each session has its own sid, and they differ
            Assert.True(first.Succeeded);
            Assert.True(second.Succeeded);
            var firstSid = first.Principal!.FindFirstValue(StandardClaims.SessionId);
            var secondSid = second.Principal!.FindFirstValue(StandardClaims.SessionId);
            Assert.False(string.IsNullOrEmpty(firstSid));
            Assert.False(string.IsNullOrEmpty(secondSid));
            Assert.NotEqual(firstSid, secondSid);
        }

        [Fact]
        public async Task SaveCodeGrantAndGetCodeGrant_SessionId_RoundTrips()
        {
            // Arrange
            var options = CreateOptions();
            await SeedClientAsync(options);

            var accessor = new GrantAccessor(new OutbackDbContext(options));
            var grant = CreateGrant(sessionId: "a-session-id");

            // Act
            await accessor.SaveCodeGrantAsync(grant);
            var loaded = await accessor.GetCodeGrantAsync(grant.Code);

            // Assert
            Assert.Equal("a-session-id", loaded.SessionId);
        }

        [Fact]
        public async Task SaveCodeGrantAndGetCodeGrant_SessionIdEmpty_RoundTripsAsEmpty()
        {
            // Arrange
            var options = CreateOptions();
            await SeedClientAsync(options);

            var accessor = new GrantAccessor(new OutbackDbContext(options));
            var grant = CreateGrant(sessionId: string.Empty);

            // Act
            await accessor.SaveCodeGrantAsync(grant);
            var loaded = await accessor.GetCodeGrantAsync(grant.Code);

            // Assert
            Assert.Equal(string.Empty, loaded.SessionId);
        }

        [Fact]
        public async Task SaveRefreshTokenGrantAndGetRefreshTokenGrant_SessionId_RoundTrips()
        {
            // Arrange
            var options = CreateOptions();
            await SeedClientAsync(options);

            var accessor = new GrantAccessor(new OutbackDbContext(options));
            var grant = CreateRefreshGrant(sessionId: "a-session-id");

            // Act
            await accessor.SaveRefreshTokenGrantAsync(grant);
            var loaded = await accessor.GetRefreshTokenGrantAsync(grant.RefreshToken);

            // Assert
            Assert.Equal("a-session-id", loaded.SessionId);
        }

        private static LocalAccount CreatePasswordOnlyAccount()
        {
            return new LocalAccount
            {
                IdentityId = IdentityId,
                LoginId = LoginId,
            };
        }

        private static (LoginService, CapturingAuthenticationService) CreateLoginService(LocalAccount localAccount)
        {
            var authService = new CapturingAuthenticationService();

            var services = new ServiceCollection();
            services.AddSingleton<IAuthenticationService>(authService);

            var httpContext = new DefaultHttpContext();
            httpContext.RequestServices = services.BuildServiceProvider();

            var loginService = new LoginService(
                new FakeLocalAccountService(localAccount),
                new FakeIdentityService(),
                new FakeIdentityAttributeStorage(),
                new FakeUsedTotpLogStorage(),
                new FakeTwoFactorAuthenticationSessionStorage(IdentityId),
                new FakeHttpContextAccessor(httpContext),
                new RandomStringGenerator(),
                NullLogger<LoginService>.Instance,
                new IdentityOptions(),
                new PasswordHashGenerator());

            return (loginService, authService);
        }

        private static DbContextOptions<OutbackDbContext> CreateOptions()
        {
            return new DbContextOptionsBuilder<OutbackDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;
        }

        private static async Task SeedClientAsync(DbContextOptions<OutbackDbContext> options)
        {
            await using var context = new OutbackDbContext(options);

            var now = DateTimeOffset.UtcNow;

            context.Clients.Add(new OutbackClient
            {
                ClientId = ClientId,
                Active = true,
                Name = "Test client",
                ClientType = ClientType.Public,
                Created = now,
                Updated = now,
            });

            await context.SaveChangesAsync();
        }

        private static AuthorizationCodeGrant CreateGrant(string sessionId)
        {
            return new AuthorizationCodeGrant
            {
                ClientId = ClientId,
                SubjectId = Guid.NewGuid().ToString(),
                Code = "a-code",
                Scope = "openid",
                Created = DateTimeOffset.UtcNow,
                Expires = DateTimeOffset.UtcNow.AddMinutes(5),
                SessionId = sessionId,
            };
        }

        private static RefreshTokenGrant CreateRefreshGrant(string sessionId)
        {
            return new RefreshTokenGrant
            {
                ClientId = ClientId,
                SubjectId = Guid.NewGuid().ToString(),
                RefreshToken = "a-refresh-token",
                Scope = "openid",
                Created = DateTimeOffset.UtcNow,
                Expires = DateTimeOffset.UtcNow.AddHours(1),
                FamilyId = Guid.NewGuid(),
                SessionId = sessionId,
            };
        }

        private sealed class FakeLocalAccountService : ILocalAccountService
        {
            private readonly LocalAccount _localAccount;

            public FakeLocalAccountService(LocalAccount localAccount)
            {
                _localAccount = localAccount;
            }

            public Task<CreateLocalAccountResult> CreateAsync(Guid identityId, string loginId, string password)
            {
                throw new NotImplementedException();
            }

            public Task<LocalAccount> GetLocalAccountAsync(string loginId, string password)
            {
                return Task.FromResult(_localAccount);
            }

            public Task<LocalAccount> GetLocalAccountAsync(Guid identityId)
            {
                return Task.FromResult(_localAccount);
            }

            public Task ChangePasswordAsync(string oldPassword, string newPassword)
            {
                throw new NotImplementedException();
            }

            public Task DeleteLocalAccountAsync(string password)
            {
                throw new NotImplementedException();
            }

            public Task ValidatePasswordAsync(string password)
            {
                throw new NotImplementedException();
            }

            public Task<string> EnableTotp()
            {
                throw new NotImplementedException();
            }
        }

        private sealed class FakeIdentityService : IIdentityService
        {
            public Task<Identity> GetIdentityAsync(Guid identityId)
            {
                return Task.FromResult(new Identity
                {
                    IdentityId = identityId,
                    GivenName = "Test",
                    Surname = "User",
                    Deleted = null,
                });
            }

            public Task<Identity> GetIdentityAsync() => throw new NotImplementedException();
            public void UpdateIdentityDetails(string firstName, string lastName, string email, string phoneNumber) => throw new NotImplementedException();
            public Task<CreateIdentityResult> CreateAsync(string firstName, string lastName, string email, string phoneNumber) => throw new NotImplementedException();
        }

        private sealed class FakeIdentityAttributeStorage : IIdentityAttributeStorage
        {
            public Task<IEnumerable<IdentityAttribute>> GetIdentityAttributesAsync(Guid identityId)
            {
                return Task.FromResult(Enumerable.Empty<IdentityAttribute>());
            }

            public Task CreateAsync(Identity identity, string attribute, string value = "") => throw new NotImplementedException();
            public Task DeleteAsync(IdentityAttribute identityAttribute) => throw new NotImplementedException();
            public Task<int> CountAdministratorsAsync() => throw new NotImplementedException();
        }

        private sealed class FakeUsedTotpLogStorage : IUsedTotpLogStorage
        {
            public Task CreateLog(UsedTotpLog usedTotp) => Task.CompletedTask;

            public Task<bool> HasBeenUsedAsync(Guid identityId, string code) => Task.FromResult(false);

            public Task PruneStaleAsync(TimeSpan maxAge) => Task.CompletedTask;
        }

        private sealed class FakeTwoFactorAuthenticationSessionStorage : ITwoFactorAuthenticationSessionStorage
        {
            public FakeTwoFactorAuthenticationSessionStorage(Guid identityId)
            {
            }

            public Task Create(TwoFactorAuthenticationSession twoFactorAuthenticationSession) => Task.CompletedTask;

            public Task<TwoFactorAuthenticationSession> Get(string sessionId) => throw new NotImplementedException();

            public Task Update(TwoFactorAuthenticationSession twoFactorAuthenticationSession) => Task.CompletedTask;

            public Task Delete(TwoFactorAuthenticationSession twoFactorAuthenticationSession) => Task.CompletedTask;
        }

        private sealed class FakeHttpContextAccessor : IHttpContextAccessor
        {
            public FakeHttpContextAccessor(HttpContext httpContext)
            {
                HttpContext = httpContext;
            }

            public HttpContext? HttpContext { get; set; }
        }

        /// <summary>
        /// Captures the principal passed to <c>SignInAsync</c> so a test can
        /// assert the signed-in session carries the <c>sid</c> claim.
        /// </summary>
        private sealed class CapturingAuthenticationService : IAuthenticationService
        {
            public ClaimsPrincipal? LastSignedInPrincipal { get; private set; }

            public Task<AuthenticateResult> AuthenticateAsync(HttpContext httpContext, string? scheme)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            public Task SignInAsync(HttpContext httpContext, string? scheme, ClaimsPrincipal user, AuthenticationProperties? properties)
            {
                LastSignedInPrincipal = user;

                return Task.CompletedTask;
            }

            public Task ChallengeAsync(HttpContext httpContext, string? scheme, AuthenticationProperties? properties)
            {
                return Task.CompletedTask;
            }

            public Task ForbidAsync(HttpContext httpContext, string? scheme, AuthenticationProperties? properties)
            {
                return Task.CompletedTask;
            }

            public Task SignOutAsync(HttpContext httpContext, string? scheme, AuthenticationProperties? properties)
            {
                return Task.CompletedTask;
            }
        }
    }
}
