using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using OtpNet;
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
    /// OIDC-005: a successful login records the authentication method(s) used
    /// (e.g. "pwd", "otp") on the session principal (one claim per method), and
    /// the code grant persists them so the ID token can carry <c>amr</c>
    /// (OIDC Core §2.5, IANA OAuth Authentication Method References). A
    /// password-only login yields amr = ["pwd"]; a TOTP login yields
    /// amr = ["pwd","otp"].
    /// </summary>
    public class LoginAmrTests
    {
        private static readonly Guid IdentityId = Guid.NewGuid();
        private const string LoginId = "amr@example.com";
        private const string Password = "correct-horse-battery-staple";
        private static readonly byte[] TotpSecret = RandomNumberGenerator.GetBytes(20);

        [Fact]
        public async Task LoginAsync_PasswordOnly_PrincipalContainsPwdAmr()
        {
            // Arrange
            var (loginService, authService) = CreateLoginService(CreatePasswordOnlyAccount());

            // Act
            var result = await loginService.LoginAsync(LoginId, Password, "localhost", false);

            // Assert: the login succeeded and the principal carries exactly one
            // amr claim, "pwd"
            Assert.True(result.Succeeded);
            Assert.NotNull(result.Principal);
            Assert.Equal(new[] { "pwd" }, ReadAmr(result.Principal));

            // ... and the same principal was signed in through the authentication service
            Assert.NotNull(authService.LastSignedInPrincipal);
            Assert.Equal(new[] { "pwd" }, ReadAmr(authService.LastSignedInPrincipal));
        }

        [Fact]
        public async Task ConfirmTotpCode_ValidCode_PrincipalContainsPwdAndOtpAmr()
        {
            // Arrange
            var (loginService, _) = CreateLoginService(CreateTotpAccount());
            var code = GenerateValidCode();

            // Act
            var result = await loginService.ConfirmTotpCode("a-session", code, "localhost", false);

            // Assert: the login succeeded and the principal carries both "pwd"
            // and "otp" amr claims
            Assert.True(result.Succeeded);
            Assert.NotNull(result.Principal);
            Assert.Equal(new[] { "pwd", "otp" }, ReadAmr(result.Principal));
        }

        [Fact]
        public async Task SaveCodeGrantAndGetCodeGrant_Amr_RoundTrips()
        {
            // Arrange
            var options = CreateOptions();
            await SeedClientAsync(options);

            var accessor = new GrantAccessor(new OutbackDbContext(options));
            var grant = CreateGrant(amr: "pwd otp");

            // Act
            await accessor.SaveCodeGrantAsync(grant);
            var loaded = await accessor.GetCodeGrantAsync(grant.Code);

            // Assert
            Assert.Equal("pwd otp", loaded.Amr);
        }

        [Fact]
        public async Task SaveCodeGrantAndGetCodeGrant_AmrEmpty_RoundTripsAsEmpty()
        {
            // Arrange
            var options = CreateOptions();
            await SeedClientAsync(options);

            var accessor = new GrantAccessor(new OutbackDbContext(options));
            var grant = CreateGrant(amr: string.Empty);

            // Act
            await accessor.SaveCodeGrantAsync(grant);
            var loaded = await accessor.GetCodeGrantAsync(grant.Code);

            // Assert
            Assert.Equal(string.Empty, loaded.Amr);
        }

        /// <summary>
        /// Returns the <c>amr</c> claim values on a principal, in order.
        /// </summary>
        private static List<string> ReadAmr(ClaimsPrincipal principal)
        {
            return principal.FindAll(StandardClaims.AuthenticationMethodsReferences).Select(m => m.Value).ToList();
        }

        private static LocalAccount CreatePasswordOnlyAccount()
        {
            return new LocalAccount
            {
                IdentityId = IdentityId,
                LoginId = LoginId,
            };
        }

        private static LocalAccount CreateTotpAccount()
        {
            return new LocalAccount
            {
                IdentityId = IdentityId,
                LoginId = LoginId,
                TwoFactorTotpEnabled = DateTimeOffset.Now,
                SharedTotpSecret = TotpSecret,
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

        private static string GenerateValidCode()
        {
            return new Totp(TotpSecret).ComputeTotp();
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

        private static AuthorizationCodeGrant CreateGrant(string amr)
        {
            return new AuthorizationCodeGrant
            {
                ClientId = "TestClient",
                SubjectId = Guid.NewGuid().ToString(),
                Code = "a-code",
                Scope = "openid",
                Created = DateTimeOffset.UtcNow,
                Expires = DateTimeOffset.UtcNow.AddMinutes(5),
                Amr = amr,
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
            private readonly List<UsedTotpLog> _logs = new();

            public Task CreateLog(UsedTotpLog usedTotp)
            {
                _logs.Add(usedTotp);

                return Task.CompletedTask;
            }

            public Task<bool> HasBeenUsedAsync(Guid identityId, string code)
            {
                return Task.FromResult(_logs.Any(m => m.IdentityId == identityId && m.Code == code));
            }

            public Task PruneStaleAsync(TimeSpan maxAge)
            {
                return Task.CompletedTask;
            }
        }

        private sealed class FakeTwoFactorAuthenticationSessionStorage : ITwoFactorAuthenticationSessionStorage
        {
            private readonly TwoFactorAuthenticationSession _session;

            public FakeTwoFactorAuthenticationSessionStorage(Guid identityId)
            {
                _session = new TwoFactorAuthenticationSession
                {
                    IdentityId = identityId,
                    SessionId = "a-session",
                    Type = TwoFactorType.Totp,
                    // A real session always carries its creation time
                    // (LoginAsync sets it); the age check in ConfirmTotpCode relies on it.
                    Created = DateTimeOffset.Now,
                };
            }

            public Task Create(TwoFactorAuthenticationSession twoFactorAuthenticationSession)
            {
                return Task.CompletedTask;
            }

            public Task<TwoFactorAuthenticationSession> Get(string sessionId)
            {
                return Task.FromResult(_session);
            }

            public Task Update(TwoFactorAuthenticationSession twoFactorAuthenticationSession)
            {
                return Task.CompletedTask;
            }

            public Task Delete(TwoFactorAuthenticationSession twoFactorAuthenticationSession)
            {
                return Task.CompletedTask;
            }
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
        /// assert the signed-in session carries the <c>amr</c> claims.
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
