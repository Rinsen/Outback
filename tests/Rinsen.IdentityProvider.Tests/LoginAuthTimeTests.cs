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
    /// OIDC-004: a successful login captures <c>auth_time</c> (the time of this
    /// end-user authentication, Unix seconds) on the session principal, and the
    /// code grant persists it so the ID token can carry it.
    /// </summary>
    public class LoginAuthTimeTests
    {
        private static readonly Guid IdentityId = Guid.NewGuid();
        private const string LoginId = "auth-time@example.com";
        private const string Password = "correct-horse-battery-staple";

        [Fact]
        public async Task LoginAsync_SuccessfulLogin_PrincipalContainsAuthTime()
        {
            // Arrange
            var (loginService, authService) = CreateLoginService();

            var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // Act
            var result = await loginService.LoginAsync(LoginId, Password, "localhost", false);

            var after = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

            // Assert: the login succeeded and the principal carries auth_time,
            // captured within the test window
            Assert.True(result.Succeeded);
            Assert.NotNull(result.Principal);

            var authTimeClaim = result.Principal.FindFirst(StandardClaims.AuthenticationTime);
            Assert.NotNull(authTimeClaim);
            Assert.True(long.TryParse(authTimeClaim.Value, out var authTime), "auth_time must be Unix seconds");
            Assert.InRange(authTime, before, after);

            // ... and the same principal was signed in through the authentication service
            Assert.NotNull(authService.LastSignedInPrincipal);
            var signedInAuthTime = authService.LastSignedInPrincipal.FindFirst(StandardClaims.AuthenticationTime);
            Assert.NotNull(signedInAuthTime);
            Assert.Equal(authTimeClaim.Value, signedInAuthTime.Value);
        }

        [Fact]
        public async Task SaveCodeGrantAndGetCodeGrant_AuthTime_RoundTrips()
        {
            // Arrange
            var options = CreateOptions();
            await SeedClientAsync(options);

            var accessor = new GrantAccessor(new OutbackDbContext(options));
            var authTime = DateTimeOffset.FromUnixTimeSeconds(1234567890L);
            var grant = CreateGrant(authTime: authTime);

            // Act
            await accessor.SaveCodeGrantAsync(grant);
            var loaded = await accessor.GetCodeGrantAsync(grant.Code);

            // Assert
            Assert.Equal(authTime, loaded.AuthTime);
        }

        [Fact]
        public async Task SaveCodeGrantAndGetCodeGrant_AuthTimeNull_RoundTripsAsNull()
        {
            // Arrange
            var options = CreateOptions();
            await SeedClientAsync(options);

            var accessor = new GrantAccessor(new OutbackDbContext(options));
            var grant = CreateGrant(authTime: null);

            // Act
            await accessor.SaveCodeGrantAsync(grant);
            var loaded = await accessor.GetCodeGrantAsync(grant.Code);

            // Assert
            Assert.Null(loaded.AuthTime);
        }

        private static (LoginService, CapturingAuthenticationService) CreateLoginService()
        {
            var options = new IdentityOptions { IterationCount = 1000 };
            var storage = new FakeLocalAccountStorage(CreateKnownAccount(options));

            var localAccountService = new LocalAccountService(
                new FakeIdentityAccessor(IdentityId),
                storage,
                options,
                new PasswordHashGenerator(),
                NullLogger<LocalAccountService>.Instance);

            var authService = new CapturingAuthenticationService();

            var services = new ServiceCollection();
            services.AddSingleton<IAuthenticationService>(authService);
            var serviceProvider = services.BuildServiceProvider();

            var httpContextAccessor = new StubHttpContextAccessor
            {
                HttpContext = new DefaultHttpContext { RequestServices = serviceProvider },
            };

            var loginService = new LoginService(
                localAccountService,
                new IdentityServiceStub(),
                new EmptyIdentityAttributeStorage(),
                new StubUsedTotpLogStorage(),
                new StubTwoFactorSessionStorage(),
                httpContextAccessor,
                new RandomStringGenerator(),
                NullLogger<LoginService>.Instance,
                options,
                new PasswordHashGenerator());

            return (loginService, authService);
        }

        /// <summary>
        /// Creates a known account through the real <see cref="LocalAccountService"/>
        /// so its stored hash is produced exactly as in production.
        /// </summary>
        private static LocalAccount CreateKnownAccount(IdentityOptions options)
        {
            var storage = new FakeLocalAccountStorage(null);

            var localAccountService = new LocalAccountService(
                new FakeIdentityAccessor(IdentityId),
                storage,
                options,
                new PasswordHashGenerator(),
                NullLogger<LocalAccountService>.Instance);

            var result = localAccountService.CreateAsync(IdentityId, LoginId, Password).GetAwaiter().GetResult();

            Assert.True(result.Succeeded);

            return result.LocalAccount!;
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
                ClientId = "TestClient",
                Active = true,
                Name = "Test client",
                ClientType = ClientType.Public,
                Created = now,
                Updated = now,
            });

            await context.SaveChangesAsync();
        }

        private static AuthorizationCodeGrant CreateGrant(DateTimeOffset? authTime)
        {
            return new AuthorizationCodeGrant
            {
                ClientId = "TestClient",
                SubjectId = Guid.NewGuid().ToString(),
                Code = "a-code",
                Scope = "openid",
                Created = DateTimeOffset.UtcNow,
                Expires = DateTimeOffset.UtcNow.AddMinutes(5),
                AuthTime = authTime,
            };
        }

        /// <summary>
        /// Mimics <c>LocalAccountStorage.GetAsync(string)</c>: returns the stored account.
        /// </summary>
        private sealed class FakeLocalAccountStorage : ILocalAccountStorage
        {
            private LocalAccount? _localAccount;

            public FakeLocalAccountStorage(LocalAccount? localAccount)
            {
                _localAccount = localAccount;
            }

            public Task CreateAsync(LocalAccount localAccount)
            {
                _localAccount = localAccount;
                return Task.CompletedTask;
            }

            public Task<LocalAccount> GetAsync(Guid identityId)
            {
                return Task.FromResult(_localAccount);
            }

            public Task<LocalAccount> GetAsync(string loginId)
            {
                return Task.FromResult(_localAccount);
            }

            public Task<List<LocalAccount>> GetAllAsync()
            {
                return Task.FromResult(new List<LocalAccount> { _localAccount! });
            }

            public Task UpdateAsync(LocalAccount localAccount)
            {
                return Task.CompletedTask;
            }

            public Task DeleteAsync(LocalAccount localAccount)
            {
                return Task.CompletedTask;
            }

            public Task UpdateFailedLoginCountAsync(LocalAccount localAccount)
            {
                return Task.CompletedTask;
            }
        }

        private sealed class FakeIdentityAccessor : IIdentityAccessor
        {
            public FakeIdentityAccessor(Guid identityId)
            {
                IdentityId = identityId;
            }

            public ClaimsPrincipal ClaimsPrincipal { get; } = null!;
            public Guid IdentityId { get; }
        }

        /// <summary>
        /// Returns a non-deleted identity so the login proceeds to sign-in.
        /// </summary>
        private sealed class IdentityServiceStub : IIdentityService
        {
            public Task<Identity> GetIdentityAsync(Guid identityId)
            {
                return Task.FromResult(new Identity
                {
                    IdentityId = identityId,
                    GivenName = "Test",
                    Surname = "User",
                    Email = LoginId,
                    EmailConfirmed = true,
                    Created = DateTimeOffset.UtcNow,
                    Updated = DateTimeOffset.UtcNow,
                    Deleted = null,
                });
            }

            public Task<Identity> GetIdentityAsync() => throw new NotImplementedException();
            public void UpdateIdentityDetails(string firstName, string lastName, string email, string phoneNumber) => throw new NotImplementedException();
            public Task<CreateIdentityResult> CreateAsync(string firstName, string lastName, string email, string phoneNumber) => throw new NotImplementedException();
        }

        private sealed class EmptyIdentityAttributeStorage : IIdentityAttributeStorage
        {
            public Task<IEnumerable<IdentityAttribute>> GetIdentityAttributesAsync(Guid identityId)
            {
                return Task.FromResult(Enumerable.Empty<IdentityAttribute>());
            }

            public Task CreateAsync(Identity identity, string attribute, string value = "") => throw new NotImplementedException();
            public Task DeleteAsync(IdentityAttribute identityAttribute) => throw new NotImplementedException();
            public Task<int> CountAdministratorsAsync() => throw new NotImplementedException();
        }

        private sealed class StubUsedTotpLogStorage : IUsedTotpLogStorage
        {
            public Task CreateLog(UsedTotpLog usedTotp) => throw new NotImplementedException();
            public Task<bool> HasBeenUsedAsync(Guid identityId, string code) => throw new NotImplementedException();
            public Task PruneStaleAsync(TimeSpan maxAge) => throw new NotImplementedException();
        }

        private sealed class StubTwoFactorSessionStorage : ITwoFactorAuthenticationSessionStorage
        {
            public Task Create(TwoFactorAuthenticationSession twoFactorAuthenticationSession) => throw new NotImplementedException();
            public Task<TwoFactorAuthenticationSession> Get(string sessionId) => throw new NotImplementedException();
            public Task Update(TwoFactorAuthenticationSession twoFactorAuthenticationSession) => throw new NotImplementedException();
            public Task Delete(TwoFactorAuthenticationSession twoFactorAuthenticationSession) => throw new NotImplementedException();
        }

        private sealed class StubHttpContextAccessor : IHttpContextAccessor
        {
            public HttpContext? HttpContext { get; set; }
        }

        /// <summary>
        /// Captures the principal passed to <c>SignInAsync</c> so a test can
        /// assert the signed-in session carries <c>auth_time</c>.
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
