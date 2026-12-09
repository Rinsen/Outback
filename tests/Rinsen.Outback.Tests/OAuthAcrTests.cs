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
    /// OIDC-008: the <c>acr_values</c> parameter (OIDC Core §3.1.2.1). When a
    /// client requests a higher Authentication Context Class than the session
    /// achieved (the session's <c>acr</c>), the Authorization Server MUST force
    /// reauthentication to reach it (ending the session and challenging to login)
    /// — or return an error when <c>prompt=none</c> forbids a user interface, or
    /// when a reauthentication already failed to reach the level (the
    /// <c>acr_reauth</c> marker) so the flow does not loop forever. Unknown
    /// <c>acr_values</c> are an <c>invalid_request</c>.
    /// </summary>
    public class OAuthAcrTests
    {
        private static readonly Guid SubjectId = Guid.NewGuid();
        private const string ClientId = "AcrWebClientId";
        private const string Scope = "openid profile";
        private const string RedirectUri = "https://my.domain/signin-oidc";
        private const string CodeChallenge = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
        private const string State = "test-state";

        [Fact]
        public async Task Authorize_AcrRequested_SessionMeetsIt_IssuesCode()
        {
            // Arrange: the session achieved level 1 (2FA), the client requests level 1
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, acr: "1");

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(acrValues: "1"));

            // Assert: the session meets the requested ACR, so the code is issued
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Equal(State, query["state"]);
            Assert.Empty(authService.SignOutSchemes);
            Assert.Empty(authService.ChallengeSchemes);
        }

        [Fact]
        public async Task Authorize_AcrLevel0Requested_SessionAcr1_IssuesCode()
        {
            // Arrange: the session achieved level 1 (2FA), the client only requests
            // level 0 (password) — a higher session meets a lower requirement
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, acr: "1");

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(acrValues: "0"));

            // Assert: the code is issued without reauthentication
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Empty(authService.SignOutSchemes);
            Assert.Empty(authService.ChallengeSchemes);
        }

        [Fact]
        public async Task Authorize_HigherAcrRequested_SessionDoesNotMeetIt_SignsOutAndChallenges()
        {
            // Arrange: the session achieved level 0 (password only), the client
            // requests level 1 (2FA)
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, acr: "0");
            SetAuthorizeRequest(controller);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(acrValues: "1"));

            // Assert: the session does not meet the ACR, so it is ended and the
            // user is challenged to login (forcing the stronger flow)
            Assert.IsType<EmptyResult>(result);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.SignOutSchemes);
            Assert.Contains(CookieAuthenticationDefaults.AuthenticationScheme, authService.ChallengeSchemes);

            // ... and the return URL carries the acr_reauth marker so a second
            // unmet attempt errors out instead of looping
            var returnUrl = authService.LastChallengeRedirectUri;
            Assert.StartsWith("/oauth/authorize", returnUrl);
            var query = QueryHelpers.ParseQuery(returnUrl.Substring(returnUrl.IndexOf('?') + 1));
            Assert.True(query.ContainsKey("acr_reauth"), "acr_reauth marker is missing from the return URL");
        }

        [Fact]
        public async Task Authorize_HigherAcrRequested_SessionDoesNotMeetIt_PromptNone_OpenIdScope_ReturnsLoginRequired()
        {
            // Arrange: the session achieved level 0, the client requests level 1
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, acr: "0");

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none", acrValues: "1"));

            // Assert: prompt=none cannot reauthenticate silently, so the error is
            // login_required (the openid scope is requested)
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal("login_required", query["error"]);
            Assert.Equal(State, query["state"]);
            Assert.False(query.ContainsKey("code"));
        }

        [Fact]
        public async Task Authorize_HigherAcrRequested_SessionDoesNotMeetIt_PromptNone_NoOpenIdScope_ReturnsInteractionRequired()
        {
            // Arrange: the session achieved level 0, the client requests level 1
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, acr: "0");

            // Act: the openid scope is not requested
            var result = await controller.Authorize(CreateAuthorizeModel(prompt: "none", scope: "profile", acrValues: "1"));

            // Assert: interaction_required (the openid scope is not requested)
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal("interaction_required", query["error"]);
            Assert.Equal(State, query["state"]);
        }

        [Fact]
        public async Task Authorize_HigherAcrRequested_SessionDoesNotMeetIt_ReauthMarkerPresent_ReturnsInteractionRequired()
        {
            // Arrange: the session achieved level 0, the client requests level 1,
            // and the acr_reauth marker is present — we already sent the user to
            // the login screen once and the level still cannot be reached
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, acr: "0");
            SetAuthorizeRequest(controller, acrReauth: true);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(acrValues: "1"));

            // Assert: instead of re-challenging forever, the request errors out
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal("interaction_required", query["error"]);
            Assert.Equal(State, query["state"]);
            Assert.False(query.ContainsKey("code"));
            Assert.Empty(authService.SignOutSchemes);
            Assert.Empty(authService.ChallengeSchemes);
        }

        [Fact]
        public async Task Authorize_UnknownAcrValues_ReturnsInvalidRequest()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, acr: "0");

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(acrValues: "urn:unknown:acr"));

            // Assert: rejected with invalid_request
            var badRequest = Assert.IsType<BadRequestObjectResult>(result);
            var error = Assert.IsType<ErrorResponse>(badRequest.Value);
            Assert.Equal("invalid_request", error.Error);
        }

        [Fact]
        public async Task Authorize_NoAcrValues_SessionAcr0_IssuesCode()
        {
            // Arrange: no acr_values requested, so the session's ACR is irrelevant
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true, acr: "0");

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel());

            // Assert: the code is issued without reauthentication
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Empty(authService.SignOutSchemes);
            Assert.Empty(authService.ChallengeSchemes);
        }

        private static AuthorizeModel CreateAuthorizeModel(string prompt = "", string scope = Scope, string acrValues = "")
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
                AcrValues = acrValues,
            };
        }

        /// <summary>
        /// Sets the request path (and optionally the <c>acr_reauth</c> marker) so
        /// the controller sees a real authorize request.
        /// </summary>
        private static void SetAuthorizeRequest(OAuthController controller, bool acrReauth = false)
        {
            var request = controller.ControllerContext.HttpContext.Request;
            request.Path = "/oauth/authorize";

            if (acrReauth)
            {
                request.QueryString = new QueryString("?acr_reauth=1");
            }
        }

        private static async Task<(OAuthController, FakeAuthenticationService, DbContextOptions<OutbackDbContext>)> CreateControllerAsync(bool consentRequired, bool authenticated, string? acr)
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
                    Name = "Acr web client",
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

                context.ClientScopes.Add(new OutbackClientScope { Client = client, Scope = openid, Created = now, Updated = now });
                context.ClientScopes.Add(new OutbackClientScope { Client = client, Scope = profile, Created = now, Updated = now });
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

            if (authenticated)
            {
                var claims = new List<Claim>
                {
                    new Claim("sub", SubjectId.ToString()),
                };

                if (acr is not null)
                {
                    claims.Add(new Claim(StandardClaims.AuthenticationContextClassReference, acr, ClaimValueTypes.String));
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
