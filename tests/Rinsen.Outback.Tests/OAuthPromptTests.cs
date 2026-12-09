using System;
using System.Collections.Generic;
using System.Linq;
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
    /// OIDC-003: the <c>prompt</c> parameter (OIDC Core §3.1.2.1). <c>none</c>
    /// completes the request without any user interface (an error is returned
    /// when authentication or consent would be required), <c>login</c> forces
    /// reauthentication, <c>consent</c> forces the consent screen, and
    /// <c>select_account</c> is accepted as a no-op. An unknown value is rejected.
    /// </summary>
    public class OAuthPromptTests
    {
        private static readonly Guid SubjectId = Guid.NewGuid();
        private const string ClientId = "PromptWebClientId";
        private const string Scope = "openid profile";
        private const string RedirectUri = "https://my.domain/signin-oidc";
        private const string CodeChallenge = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
        private const string State = "test-state";

        [Fact]
        public async Task Authorize_PromptNone_Authenticated_ConsentNotRequired_IssuesCode()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none"));

            // Assert: the code is issued without any user interface
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Equal(State, query["state"]);
        }

        [Fact]
        public async Task Authorize_PromptNone_Authenticated_ValidConsent_IssuesCode()
        {
            // Arrange: the user already consented within the lifetime
            var (controller, _, options) = await CreateControllerAsync(consentRequired: true, authenticated: true);
            await SeedConsentAsync(options, expired: false);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none"));

            // Assert: the code is issued without any user interface
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Equal(State, query["state"]);
        }

        [Fact]
        public async Task Authorize_PromptNone_Authenticated_ConsentRequired_NoConsent_ReturnsConsentRequired()
        {
            // Arrange: consent is required but no valid consent exists
            var (controller, _, _) = await CreateControllerAsync(consentRequired: true, authenticated: true);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none"));

            // Assert: no consent screen is shown (prompt=none), an error is returned instead
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal("consent_required", query["error"]);
            Assert.Equal(State, query["state"]);
            Assert.False(query.ContainsKey("code"));
        }

        [Fact]
        public async Task Authorize_PromptNone_Unauthenticated_OpenIdScope_ReturnsLoginRequired()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: false);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none"));

            // Assert: login_required (the openid scope is requested)
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal("login_required", query["error"]);
            Assert.Equal(State, query["state"]);
        }

        [Fact]
        public async Task Authorize_PromptNone_Unauthenticated_NoOpenIdScope_ReturnsInteractionRequired()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: false);

            // Act: the openid scope is not requested
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none", scope: "profile"));

            // Assert: interaction_required (the openid scope is not requested)
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal("interaction_required", query["error"]);
            Assert.Equal(State, query["state"]);
        }

        [Fact]
        public async Task Authorize_PromptLogin_Authenticated_SignsOutAndChallengesWithoutLoginPrompt()
        {
            // Arrange
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);
            SetAuthorizeRequest(controller, "login");

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "login"));

            // Assert: the session is ended and the user is challenged to login
            Assert.IsType<EmptyResult>(result);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.ChallengeSchemes);

            // ... and the return URL does not re-request prompt=login (no reauth loop)
            var query = ParseRedirectQuery(authService.LastChallengeRedirectUri);
            Assert.False(query.ContainsKey("prompt") && query["prompt"].Contains("login"));
        }

        [Fact]
        public async Task Authorize_PromptLogin_Unauthenticated_ChallengesToLogin()
        {
            // Arrange
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: false);
            SetAuthorizeRequest(controller, "login");

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "login"));

            // Assert: challenged to login (no sign-out needed, there is no session)
            Assert.IsType<EmptyResult>(result);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.ChallengeSchemes);
            Assert.DoesNotContain(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
        }

        [Fact]
        public async Task Authorize_PromptConsent_Authenticated_ValidConsent_ShowsConsentScreen()
        {
            // Arrange: the user already consented within the lifetime
            var (controller, _, options) = await CreateControllerAsync(consentRequired: true, authenticated: true);
            await SeedConsentAsync(options, expired: false);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "consent"));

            // Assert: the consent screen is presented even though a valid consent exists
            var viewResult = Assert.IsType<ViewResult>(result);
            Assert.Equal("Consent", viewResult.ViewName);
        }

        [Fact]
        public async Task Authorize_PromptConsent_Authenticated_NoConsent_ShowsConsentScreen()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: true, authenticated: true);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "consent"));

            // Assert: the consent screen is presented
            var viewResult = Assert.IsType<ViewResult>(result);
            Assert.Equal("Consent", viewResult.ViewName);
        }

        [Fact]
        public async Task Authorize_PromptSelectAccount_Authenticated_IssuesCode()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);

            // Act: select_account is accepted as a no-op (this IdP has no account-selection UI)
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "select_account"));

            // Assert: the code is issued
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Equal(State, query["state"]);
        }

        [Fact]
        public async Task Authorize_PromptUnknown_ReturnsInvalidRequest()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "bogus"));

            // Assert: rejected with invalid_request
            var badRequest = Assert.IsType<BadRequestObjectResult>(result);
            var error = Assert.IsType<ErrorResponse>(badRequest.Value);
            Assert.Equal("invalid_request", error.Error);
        }

        [Fact]
        public async Task Authorize_PromptLoginConsent_Authenticated_ChallengePreservesConsent()
        {
            // Arrange
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);
            SetAuthorizeRequest(controller, "login consent");

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "login consent"));

            // Assert: the session is ended and the user is challenged to login
            Assert.IsType<EmptyResult>(result);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.ChallengeSchemes);

            // ... and the return URL keeps prompt=consent (login is stripped, consent preserved)
            var query = ParseRedirectQuery(authService.LastChallengeRedirectUri);
            Assert.Equal("consent", query["prompt"]);
        }

        [Fact]
        public async Task Authorize_PromptNoneLogin_Authenticated_NoneWins()
        {
            // Arrange
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);

            // Act: none and login conflict; none wins (no user interface)
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none login"));

            // Assert: the code is issued (none wins), no challenge
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Empty(authService.ChallengeSchemes);
        }

        private static AuthorizeModel CreateAuthorizeModel(string prompt, string scope = Scope)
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
            };
        }

        /// <summary>
        /// Parses the query of a redirect URI, resolving a relative path (the
        /// return URL the controller challenges with, e.g.
        /// <c>/oauth/authorize?...</c>) against a base so <see cref="Uri"/> can
        /// read its <c>Query</c>.
        /// </summary>
        private static Dictionary<string, StringValues> ParseRedirectQuery(string redirectUri)
        {
            Uri uri;
            try
            {
                uri = new Uri(redirectUri);
            }
            catch (UriFormatException)
            {
                // The return URL is a relative path; resolve it against a base.
                uri = new Uri(new Uri("http://localhost"), redirectUri);
            }

            return QueryHelpers.ParseQuery(uri.Query);
        }

        /// <summary>
        /// Sets the request path and query string so the return URL built by
        /// <c>RedirectToLoginAsync</c> reflects a real authorize request.
        /// </summary>
        private static void SetAuthorizeRequest(OAuthController controller, string prompt)
        {
            var request = controller.ControllerContext.HttpContext.Request;
            request.Path = "/oauth/authorize";
            request.QueryString = new QueryString($"?prompt={Uri.EscapeDataString(prompt)}");
        }

        private static async Task SeedConsentAsync(DbContextOptions<OutbackDbContext> options, bool expired)
        {
            await using var context = new OutbackDbContext(options);

            var client = await context.Clients.SingleAsync(m => m.ClientId == ClientId);

            context.PersistedGrants.Add(new OutbackPersistedGrant
            {
                ClientId = client.Id,
                SubjectId = SubjectId,
                Scope = Scope,
                Created = DateTimeOffset.UtcNow.AddHours(-1),
                Expires = expired ? DateTimeOffset.UtcNow.AddMinutes(-5) : DateTimeOffset.UtcNow.AddHours(1),
            });

            await context.SaveChangesAsync();
        }

        private static async Task<(OAuthController, FakeAuthenticationService, DbContextOptions<OutbackDbContext>)> CreateControllerAsync(bool consentRequired, bool authenticated)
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
                    Name = "Prompt web client",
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
                httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                {
                    new Claim("sub", SubjectId.ToString()),
                }, "Test"));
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
        /// A no-op temp-data provider; the prompt flow under test never reads or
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
        /// The prompt flow under test never creates a refresh token, so this is never called.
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
