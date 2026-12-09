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
    /// OIDC-012: the <c>session_state</c> value (OIDC Session Management 1.0).
    /// It is an opaque, per-session value derived from the session identifier
    /// (<c>sid</c>), present in both the redirect and <c>form_post</c> code
    /// responses, and stable for the session so a Relying Party can detect when
    /// the session changes.
    /// </summary>
    public class OAuthSessionStateTests
    {
        private static readonly Guid SubjectId = Guid.NewGuid();
        private const string ClientId = "SessionStateWebClientId";
        private const string Scope = "openid profile email";
        private const string RedirectUri = "https://my.domain/signin-oidc";
        private const string CodeChallenge = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
        private const string State = "test-state";
        private const string SessionId = "0123456789abcdef0123456789abcdef";

        [Fact]
        public async Task Authorize_RedirectResponse_SessionStateIsNonEmpty()
        {
            // Arrange: an authenticated session (with a sid)
            var (controller, _, _) = await CreateControllerAsync(sessionId: SessionId);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel());

            // Assert: the redirect carries a non-empty session_state
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("session_state"));
            Assert.False(string.IsNullOrEmpty(query["session_state"]));
        }

        [Fact]
        public async Task Authorize_SameSession_SessionStateIsStable()
        {
            // Arrange: an authenticated session (with a sid)
            var (controller, _, _) = await CreateControllerAsync(sessionId: SessionId);

            // Act: two authorize requests for the same session
            var first = await controller.Authorize(CreateAuthorizeModel());
            var second = await controller.Authorize(CreateAuthorizeModel());

            // Assert: the session_state is stable for the session
            var firstQuery = QueryHelpers.ParseQuery(new Uri(Assert.IsType<RedirectResult>(first).Url).Query);
            var secondQuery = QueryHelpers.ParseQuery(new Uri(Assert.IsType<RedirectResult>(second).Url).Query);
            Assert.False(string.IsNullOrEmpty(firstQuery["session_state"]));
            Assert.Equal(firstQuery["session_state"], secondQuery["session_state"]);
        }

        [Fact]
        public async Task Authorize_DifferentSessions_SessionStateDiffers()
        {
            // Arrange: two distinct sessions (different sids)
            var (controllerA, _, _) = await CreateControllerAsync(sessionId: "0123456789abcdef0123456789abcdef");
            var (controllerB, _, _) = await CreateControllerAsync(sessionId: "fedcba9876543210fedcba9876543210");

            // Act
            var resultA = await controllerA.Authorize(CreateAuthorizeModel());
            var resultB = await controllerB.Authorize(CreateAuthorizeModel());

            // Assert: the session_state differs between sessions
            var queryA = QueryHelpers.ParseQuery(new Uri(Assert.IsType<RedirectResult>(resultA).Url).Query);
            var queryB = QueryHelpers.ParseQuery(new Uri(Assert.IsType<RedirectResult>(resultB).Url).Query);
            Assert.NotEqual(queryA["session_state"], queryB["session_state"]);
        }

        [Fact]
        public async Task Authorize_FormPostResponse_SessionStateIsNonEmpty()
        {
            // Arrange: an authenticated session (with a sid), form_post response mode
            var (controller, _, _) = await CreateControllerAsync(sessionId: SessionId);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(responseMode: "form_post"));

            // Assert: the form_post model carries a non-empty session_state
            var viewResult = Assert.IsType<ViewResult>(result);
            var model = Assert.IsType<AuthorizeResponse>(viewResult.ViewData.Model);
            Assert.False(string.IsNullOrEmpty(model.SessionState));
        }

        [Fact]
        public void SessionState_Create_NonEmptyForSession()
        {
            // Act
            var sessionState = SessionState.Create(SessionId);

            // Assert
            Assert.False(string.IsNullOrEmpty(sessionState));
        }

        [Fact]
        public void SessionState_Create_StableForSession()
        {
            // Act
            var first = SessionState.Create(SessionId);
            var second = SessionState.Create(SessionId);

            // Assert
            Assert.Equal(first, second);
        }

        [Fact]
        public void SessionState_Create_DiffersForDifferentSessions()
        {
            // Act
            var a = SessionState.Create("0123456789abcdef0123456789abcdef");
            var b = SessionState.Create("fedcba9876543210fedcba9876543210");

            // Assert
            Assert.NotEqual(a, b);
        }

        [Fact]
        public void SessionState_Create_NullForEmptySession()
        {
            // Act
            var nullResult = SessionState.Create(null);
            var emptyResult = SessionState.Create(string.Empty);

            // Assert
            Assert.Null(nullResult);
            Assert.Null(emptyResult);
        }

        private static AuthorizeModel CreateAuthorizeModel(string responseMode = "")
        {
            return new AuthorizeModel
            {
                ClientId = ClientId,
                CodeChallenge = CodeChallenge,
                CodeChallengeMethod = "S256",
                RedirectUri = RedirectUri,
                ResponseType = "code",
                ResponseMode = responseMode,
                Scope = Scope,
                State = State,
            };
        }

        private static async Task<(OAuthController, FakeAuthenticationService, DbContextOptions<OutbackDbContext>)> CreateControllerAsync(string? sessionId)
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

                var email = new OutbackScope
                {
                    ScopeName = "email",
                    DisplayName = "Email",
                    Description = "Your email address",
                    Enabled = true,
                    Created = now,
                    Updated = now,
                };

                context.Scopes.Add(openid);
                context.Scopes.Add(profile);
                context.Scopes.Add(email);

                var client = new OutbackClient
                {
                    ClientId = ClientId,
                    Active = true,
                    Name = "Session state web client",
                    ClientType = ClientType.Public,
                    ConsentRequired = false,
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

                context.ClientScopes.Add(new OutbackClientScope { Client = client, Scope = openid, Created = now, Updated = now });
                context.ClientScopes.Add(new OutbackClientScope { Client = client, Scope = profile, Created = now, Updated = now });
                context.ClientScopes.Add(new OutbackClientScope { Client = client, Scope = email, Created = now, Updated = now });
                context.ClientLoginRedirectUris.Add(new OutbackClientLoginRedirectUri { Client = client, LoginRedirectUri = RedirectUri, Created = now, Updated = now });
                context.ClientSupportedGrantTypes.Add(new OutbackClientSupportedGrantType { Client = client, GrantType = "authorization_code", Created = now, Updated = now });

                await context.SaveChangesAsync();
            }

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

            var claims = new List<Claim>
            {
                new Claim("sub", SubjectId.ToString()),
            };

            if (sessionId is not null)
            {
                claims.Add(new Claim(StandardClaims.SessionId, sessionId, ClaimValueTypes.String));
            }

            httpContext.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));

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

        private sealed class FakeAuthenticationService : IAuthenticationService
        {
            public List<string> SignOutSchemes { get; } = new List<string>();

            public List<string> ChallengeSchemes { get; } = new List<string>();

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
