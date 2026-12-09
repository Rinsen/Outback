using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Rinsen.IdentityProvider.Outback;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Claims;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Configuration;
using Rinsen.Outback.Controllers;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Helpers;
using Rinsen.Outback.Models;
using Rinsen.Outback.Tests.Helpers;
using Xunit;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// OIDC-004: the <c>max_age</c> parameter (OIDC Core §3.1.3.4). When
    /// supplied, the Authorization Server MUST force reauthentication if the
    /// last end-user authentication (the session's <c>auth_time</c>) is older
    /// than <c>max_age</c> seconds; otherwise the existing session is reused.
    /// A session without a recorded <c>auth_time</c> is treated as stale.
    /// </summary>
    public class OAuthMaxAgeTests
    {
        private static readonly Guid SubjectId = Guid.NewGuid();
        private const string ClientId = "MaxAgeWebClientId";
        private const string Scope = "openid profile";
        private const string RedirectUri = "https://my.domain/signin-oidc";
        private const string CodeChallenge = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
        private const string State = "test-state";

        [Fact]
        public async Task Authorize_MaxAge_FreshSession_IssuesCode()
        {
            // Arrange: the last authentication was 60 seconds ago, within max_age
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, authTime: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 60);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(maxAge: 300));

            // Assert: the session is fresh, so the code is issued without any user interface
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Equal(State, query["state"]);
            Assert.Empty(authService.SignOutSchemes);
            Assert.Empty(authService.ChallengeSchemes);
        }

        [Fact]
        public async Task Authorize_MaxAge_FreshSession_PromptNone_IssuesCode()
        {
            // Arrange: the last authentication was 60 seconds ago, within max_age
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, authTime: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 60);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none", maxAge: 300));

            // Assert: the session is fresh, so the code is issued without any user interface
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Equal(State, query["state"]);
        }

        [Fact]
        public async Task Authorize_MaxAge_StaleSession_SignsOutAndChallenges()
        {
            // Arrange: the last authentication was an hour ago, older than max_age
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, authTime: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3600);
            SetAuthorizeRequest(controller);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(maxAge: 300));

            // Assert: the session is stale, so it is ended and the user is challenged to login
            Assert.IsType<EmptyResult>(result);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.ChallengeSchemes);

            // ... and the return URL goes back to the authorize request
            Assert.StartsWith("/oauth/authorize", authService.LastChallengeRedirectUri);
        }

        [Fact]
        public async Task Authorize_MaxAge_NoAuthTimeClaim_SignsOutAndChallenges()
        {
            // Arrange: the session did not record an authentication time (e.g. a
            // pre-existing session), so it is treated as stale
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, authTime: null);
            SetAuthorizeRequest(controller);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(maxAge: 300));

            // Assert: the session is treated as stale, so it is ended and the user is challenged to login
            Assert.IsType<EmptyResult>(result);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.ChallengeSchemes);
        }

        [Fact]
        public async Task Authorize_MaxAge_StaleSession_PromptNone_OpenIdScope_ReturnsLoginRequired()
        {
            // Arrange: the last authentication was an hour ago, older than max_age
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, authTime: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3600);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none", maxAge: 300));

            // Assert: prompt=none cannot reauthenticate silently, so the error is
            // login_required (the openid scope is requested)
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal("login_required", query["error"]);
            Assert.Equal(State, query["state"]);
            Assert.False(query.ContainsKey("code"));
        }

        [Fact]
        public async Task Authorize_MaxAge_StaleSession_PromptNone_NoOpenIdScope_ReturnsInteractionRequired()
        {
            // Arrange: the last authentication was an hour ago, older than max_age
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, authTime: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 3600);

            // Act: the openid scope is not requested
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none", scope: "profile", maxAge: 300));

            // Assert: interaction_required (the openid scope is not requested)
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal("interaction_required", query["error"]);
            Assert.Equal(State, query["state"]);
        }

        [Fact]
        public async Task Authorize_NegativeMaxAge_ReturnsInvalidRequest()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, authTime: DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 60);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(maxAge: -1));

            // Assert: rejected with invalid_request
            var badRequest = Assert.IsType<BadRequestObjectResult>(result);
            var error = Assert.IsType<ErrorResponse>(badRequest.Value);
            Assert.Equal("invalid_request", error.Error);
        }

        private static AuthorizeModel CreateAuthorizeModel(string prompt = "", string scope = Scope, int? maxAge = null)
        {
            return new AuthorizeModel
            {
                ClientId = ClientId,
                CodeChallenge = CodeChallenge,
                CodeChallengeMethod = "S256",
                RedirectUri = RedirectUri,
                ResponseType = "code",
                Scope = scope,
                State = State,
                Prompt = prompt,
                MaxAge = maxAge,
            };
        }

        /// <summary>
        /// Sets the request path so the return URL built by
        /// <c>RedirectToLoginAsync</c> reflects a real authorize request.
        /// </summary>
        private static void SetAuthorizeRequest(OAuthController controller)
        {
            var request = controller.ControllerContext.HttpContext.Request;
            request.Path = "/oauth/authorize";
        }

        private static async Task<(OAuthController, FakeAuthenticationService, DbContextOptions<OutbackDbContext>)> CreateControllerAsync(bool consentRequired, bool authenticated, long? authTime)
        {
            var options = new DbContextOptionsBuilder<OutbackDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;

            await using (var context = new OutbackDbContext(options))
            {
                var now = DateTimeOffset.UtcNow;

                var openid = new OutbackScope
                {
                    ScopeName = "openid",
                    DisplayName = "OpenID Connect",
                    Description = "Verify who you are",
                    Enabled = true,
                    Created = now,
                    Updated = now,
                };

                var profile = new OutbackScope
                {
                    ScopeName = "profile",
                    DisplayName = "Profile",
                    Description = "Your profile information",
                    Enabled = true,
                    Created = now,
                    Updated = now,
                };

                context.Scopes.Add(openid);
                context.Scopes.Add(profile);

                var client = new OutbackClient
                {
                    ClientId = ClientId,
                    Active = true,
                    Name = "MaxAge web client",
                    ClientType = ClientType.Public,
                    ConsentRequired = consentRequired,
                    SaveConsent = true,
                    SavedConsentLifetime = 60,
                    AuthorityCodeLifetime = 60,
                    AccessTokenLifetime = 3600,
                    IssueRefreshToken = false,
                    IssueIdentityToken = true,
                    Created = now,
                    Updated = now,
                };

                context.Clients.Add(client);
                await context.SaveChangesAsync();

                // Note: the child entities initialize their parent navigations to new
                // instances, so the links must be set through the navigations — setting
                // the raw FKs would make EF track the empty initialized navigations as
                // new rows and repoint the FKs to them.
                context.ClientScopes.Add(new OutbackClientScope { Client = client, Scope = openid, Created = now, Updated = now });
                context.ClientScopes.Add(new OutbackClientScope { Client = client, Scope = profile, Created = now, Updated = now });
                context.ClientLoginRedirectUris.Add(new OutbackClientLoginRedirectUri { Client = client, LoginRedirectUri = RedirectUri, Created = now, Updated = now });
                context.ClientSupportedGrantTypes.Add(new OutbackClientSupportedGrantType { Client = client, GrantType = "authorization_code", Created = now, Updated = now });

                await context.SaveChangesAsync();
            }

            // One shared DbContext instance backs the accessors (InMemory), mirroring how
            // the app resolves scoped accessors against the same context.
            var sharedContext = new OutbackDbContext(options);

            var grantAccessor = new GrantAccessor(sharedContext);
            var clientAccessor = new ClientAccessor(sharedContext);

            var authorizationCodeGrantHandler = new AuthorizationCodeGrantTypeHandler(
                new CodeGrantActiveConfigurationAccessor(),
                new FakeTokenService(),
                grantAccessor,
                new NotUsedRefreshTokenGrantTypeHandler(),
                new RandomStringGenerator(),
                NullLogger<AuthorizationCodeGrantTypeHandler>.Instance);

            var clientService = new Rinsen.Outback.Clients.ClientService(clientAccessor, NullLogger<Rinsen.Outback.Clients.ClientService>.Instance);

            var authService = new FakeAuthenticationService();

            var services = new ServiceCollection();
            services.AddSingleton<IAuthenticationService>(authService);
            var serviceProvider = services.BuildServiceProvider();

            var httpContext = new DefaultHttpContext
            {
                RequestServices = serviceProvider,
            };

            if (authenticated)
            {
                var claims = new List<Claim>
                {
                    new Claim("sub", SubjectId.ToString()),
                };

                if (authTime is not null)
                {
                    claims.Add(new Claim(StandardClaims.AuthenticationTime, authTime.Value.ToString(), ClaimValueTypes.Integer64));
                }

                httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
            }

            var controller = new OAuthController(
                clientService,
                new IGrantTypeHandler[] { authorizationCodeGrantHandler },
                NullLogger<OAuthController>.Instance,
                new FakeUserInfoAccessor(),
                new FakeGrantAccessor(null),
                new NoOpBackchannelLogoutNotifier(),
                new InMemoryPushedAuthorizationRequestStore())
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = httpContext,
                },
            };

            // Controller.View() reads TempData; provide it directly so the
            // consent-screen tests don't need the full MVC view-feature
            // dependency chain (session, distributed cache, ...) in DI.
            controller.TempData = new TempDataDictionary(httpContext, new FakeTempDataProvider());

            return (controller, authService, options);
        }

        private sealed class FakeUserInfoAccessor : IUserInfoAccessor
        {
            public Task<Dictionary<string, string>> GetUserInfoClaims(string subjectId, IEnumerable<string> scopes)
            {
                return Task.FromResult(new Dictionary<string, string>());
            }
        }

        /// <summary>
        /// A no-op temp-data provider; the max_age flow under test never reads or
        /// writes temp data, so this only exists to satisfy
        /// <see cref="TempDataDictionary"/>'s constructor.
        /// </summary>
        private sealed class FakeTempDataProvider : ITempDataProvider
        {
            public IDictionary<string, object> LoadTempData(HttpContext context)
            {
                return new Dictionary<string, object>();
            }

            public void SaveTempData(HttpContext context, IDictionary<string, object> values)
            {
            }
        }

        /// <summary>
        /// Records the sign-out and challenge calls so a test can assert on the
        /// scheme and the return URL the controller challenged with.
        /// </summary>
        private sealed class FakeAuthenticationService : IAuthenticationService
        {
            public List<string> SignOutSchemes { get; } = new List<string>();

            public List<string> ChallengeSchemes { get; } = new List<string>();

            public string LastChallengeRedirectUri { get; private set; } = string.Empty;

            public Task<AuthenticateResult> AuthenticateAsync(HttpContext httpContext, string? scheme)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            public Task SignInAsync(HttpContext httpContext, string? scheme, ClaimsPrincipal user, AuthenticationProperties? properties)
            {
                return Task.CompletedTask;
            }

            public Task ChallengeAsync(HttpContext httpContext, string? scheme, AuthenticationProperties? properties)
            {
                ChallengeSchemes.Add(scheme ?? string.Empty);
                LastChallengeRedirectUri = properties?.RedirectUri ?? string.Empty;
                return Task.CompletedTask;
            }

            public Task ForbidAsync(HttpContext httpContext, string? scheme, AuthenticationProperties? properties)
            {
                return Task.CompletedTask;
            }

            public Task SignOutAsync(HttpContext httpContext, string? scheme, AuthenticationProperties? properties)
            {
                SignOutSchemes.Add(scheme ?? string.Empty);
                return Task.CompletedTask;
            }
        }

        /// <summary>
        /// The max_age flow under test never creates a refresh token, so this is never called.
        /// </summary>
        private sealed class NotUsedRefreshTokenGrantTypeHandler : IRefreshTokenGrantTypeHandler
        {
            public Task<string> CreateNewRefreshTokenAsync(Client client, string scope, string subjectId, Guid familyId, string sessionId)
            {
                throw new NotImplementedException();
            }
        }

        private sealed class CodeGrantActiveConfigurationAccessor : IOutbackConfigurationAccessor
        {
            public Task<bool> IsDeviceAuthorizationGrantActiveAsync() => Task.FromResult(false);

            public Task<bool> IsClientCredentialsGrantActiveAsync() => Task.FromResult(false);

            public Task<bool> IsRefreshTokenGrantActiveAsync() => Task.FromResult(false);

            public Task<bool> IsCodeGrantActiveAsync() => Task.FromResult(true);

            public Task<bool> IsClientSecretBasicAuthenticationActiveAsync() => Task.FromResult(false);

            public Task<bool> IsClientSecretPostAuthenticationActiveAsync() => Task.FromResult(false);
        }
    }
}
