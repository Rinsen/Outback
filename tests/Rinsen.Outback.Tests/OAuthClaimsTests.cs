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
    /// OIDC-009: the <c>claims</c> parameter (OIDC Core §5.5). The parameter
    /// must be a JSON object of claim names (each possibly marked
    /// <c>essential</c>); a URI (a remote claims document) or malformed JSON is
    /// an <c>invalid_request</c>. A valid request is carried on the code grant
    /// so the token endpoint can filter the ID token's claims and enforce
    /// essential claims.
    /// </summary>
    public class OAuthClaimsTests
    {
        private static readonly Guid SubjectId = Guid.NewGuid();
        private const string ClientId = "ClaimsWebClientId";
        private const string Scope = "openid profile email";
        private const string RedirectUri = "https://my.domain/signin-oidc";
        private const string CodeChallenge = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
        private const string State = "test-state";

        [Fact]
        public async Task Authorize_ValidClaimsRequest_IssuesCode()
        {
            // Arrange: a valid claims request (a JSON object of claim names)
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(claims: "{\"email\":{\"essential\":true}}"));

            // Assert: the valid claims request does not block the code
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Equal(State, query["state"]);
            Assert.Empty(authService.SignOutSchemes);
            Assert.Empty(authService.ChallengeSchemes);
        }

        [Fact]
        public async Task Authorize_ValidClaimsRequest_GrantCapturesClaims()
        {
            // Arrange: a valid claims request
            var (controller, _, options) = await CreateControllerAsync(consentRequired: false, authenticated: true);
            const string claims = "{\"email\":{\"essential\":true}}";

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel(claims: claims));

            // Assert: the code is issued
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));

            // ... and the saved grant carries the claims parameter, so the
            // token endpoint can act on it
            var code = query["code"];
            await using var context = new OutbackDbContext(options);
            var grant = await context.CodeGrants.SingleOrDefaultAsync(m => m.Code == code);
            Assert.NotNull(grant);
            Assert.Equal(claims, grant.Claims);
        }

        [Fact]
        public async Task Authorize_NoClaimsRequest_IssuesCode()
        {
            // Arrange: no claims parameter
            var (controller, authService, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel());

            // Assert: the code is issued (current behavior)
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Empty(authService.SignOutSchemes);
            Assert.Empty(authService.ChallengeSchemes);
        }

        [Fact]
        public async Task Authorize_InvalidClaimsJson_ReturnsInvalidRequest()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);

            // Act: malformed JSON
            var result = await controller.Authorize(CreateAuthorizeModel(claims: "{not valid json"));

            // Assert: rejected with invalid_request
            var badRequest = Assert.IsType<BadRequestObjectResult>(result);
            var error = Assert.IsType<ErrorResponse>(badRequest.Value);
            Assert.Equal("invalid_request", error.Error);
        }

        [Fact]
        public async Task Authorize_ClaimsUri_ReturnsInvalidRequest()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);

            // Act: a URI references a remote claims document, which is not
            // supported
            var result = await controller.Authorize(CreateAuthorizeModel(claims: "https://example.com/claims.json"));

            // Assert: rejected with invalid_request
            var badRequest = Assert.IsType<BadRequestObjectResult>(result);
            var error = Assert.IsType<ErrorResponse>(badRequest.Value);
            Assert.Equal("invalid_request", error.Error);
        }

        [Fact]
        public async Task Authorize_ClaimsArray_ReturnsInvalidRequest()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync(consentRequired: false, authenticated: true);

            // Act: a JSON array is not a claims object
            var result = await controller.Authorize(CreateAuthorizeModel(claims: "[\"email\"]"));

            // Assert: rejected with invalid_request
            var badRequest = Assert.IsType<BadRequestObjectResult>(result);
            var error = Assert.IsType<ErrorResponse>(badRequest.Value);
            Assert.Equal("invalid_request", error.Error);
        }

        private static AuthorizeModel CreateAuthorizeModel(string claims = "")
        {
            return new AuthorizeModel
            {
                ClientId = ClientId,
                CodeChallenge = CodeChallenge,
                CodeChallengeMethod = "S256",
                RedirectUri = RedirectUri,
                ResponseType = "code",
                Scope = Scope,
                State = State,
                Claims = claims,
            };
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
                    Name = "Claims web client",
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

            if (authenticated)
            {
                var claims = new List<Claim>
                {
                    new Claim("sub", SubjectId.ToString()),
                };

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
