using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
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
    /// OIDC-001: the authorization-code consent flow in the production app (EF storage).
    /// A client with ConsentRequired must show the consent screen the first time;
    /// approving records the consent (when the client saves consent) and issues a code;
    /// rejecting redirects back with error=access_denied; a second authorize within the
    /// consent lifetime issues a code without prompting again; an expired consent re-prompts.
    /// </summary>
    public class OAuthConsentTests
    {
        private static readonly Guid SubjectId = Guid.NewGuid();
        private const string ClientId = "ConsentWebClientId";
        private const string Scope = "openid profile";
        private const string RedirectUri = "https://my.domain/signin-oidc";
        private const string CodeChallenge = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
        private const string State = "test-state";

        [Fact]
        public async Task Authorize_ConsentRequired_NoConsent_ShowsConsentScreen()
        {
            // Arrange
            var (controller, options) = await CreateControllerAsync(consentRequired: true);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel());

            // Assert: the consent screen is presented and nothing is issued
            var viewResult = Assert.IsType<ViewResult>(result);
            Assert.Equal("Consent", viewResult.ViewName);

            await using var context = new OutbackDbContext(options);
            Assert.Equal(0, await context.CodeGrants.CountAsync());
            Assert.Equal(0, await context.PersistedGrants.CountAsync());
        }

        [Fact]
        public async Task Consent_Approve_SavesConsentAndRedirectsWithCode()
        {
            // Arrange
            var (controller, options) = await CreateControllerAsync(consentRequired: true);

            // Act
            var result = await controller.Consent(CreateConsentModel(authorize: true));

            // Assert: redirected back to the client with a code and the state echoed
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Equal(State, query["state"]);

            // ... and the consent was persisted for the consenting user
            await using var context = new OutbackDbContext(options);
            var consent = await context.PersistedGrants.SingleAsync();
            Assert.Equal(SubjectId, consent.SubjectId);
            Assert.Equal(Scope, consent.Scope);
            Assert.True(consent.Expires > DateTimeOffset.UtcNow);

            // ... and a code grant was issued for the consenting user
            var codeGrant = await context.CodeGrants.SingleAsync();
            Assert.Equal(SubjectId, codeGrant.SubjectId);
            Assert.Equal(RedirectUri, codeGrant.RedirectUri);
        }

        [Fact]
        public async Task Authorize_WithValidConsent_IssuesCodeWithoutConsentScreen()
        {
            // Arrange: the user already consented within the lifetime
            var (controller, options) = await CreateControllerAsync(consentRequired: true);
            await SeedConsentAsync(options, expired: false);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel());

            // Assert: the code is issued directly, without the consent screen
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Equal(State, query["state"]);
        }

        [Fact]
        public async Task Consent_Reject_RedirectsWithAccessDenied()
        {
            // Arrange
            var (controller, options) = await CreateControllerAsync(consentRequired: true);

            // Act
            var result = await controller.Consent(CreateConsentModel(authorize: false));

            // Assert: the client is redirected back with error=access_denied and the state
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.Equal("access_denied", query["error"]);
            Assert.Equal(State, query["state"]);
            Assert.False(query.ContainsKey("code"));

            // ... and neither a consent nor a code grant was recorded
            await using var context = new OutbackDbContext(options);
            Assert.Equal(0, await context.PersistedGrants.CountAsync());
            Assert.Equal(0, await context.CodeGrants.CountAsync());
        }

        [Fact]
        public async Task Authorize_ExpiredConsent_ShowsConsentScreenAgain()
        {
            // Arrange: the consent exists but has expired
            var (controller, options) = await CreateControllerAsync(consentRequired: true);
            await SeedConsentAsync(options, expired: true);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel());

            // Assert: an expired consent re-prompts
            var viewResult = Assert.IsType<ViewResult>(result);
            Assert.Equal("Consent", viewResult.ViewName);
        }

        [Fact]
        public async Task Authorize_ConsentNotRequired_IssuesCodeDirectly()
        {
            // Arrange: a client that never requires consent (regression: existing behavior)
            var (controller, options) = await CreateControllerAsync(consentRequired: false);

            // Act
            var result = await controller.Authorize(CreateAuthorizeModel());

            // Assert: the code is issued directly, without the consent screen
            var redirect = Assert.IsType<RedirectResult>(result);
            var query = QueryHelpers.ParseQuery(new Uri(redirect.Url).Query);
            Assert.True(query.ContainsKey("code"));
            Assert.Equal(State, query["state"]);
        }

        private static AuthorizeModel CreateAuthorizeModel()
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
            };
        }

        private static ConsentModel CreateConsentModel(bool authorize)
        {
            return new ConsentModel
            {
                Authorize = authorize,
                ClientId = ClientId,
                CodeChallenge = CodeChallenge,
                CodeChallengeMethod = "S256",
                RedirectUri = RedirectUri,
                ResponseType = "code",
                Scope = Scope,
                State = State,
            };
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

        private static async Task<(OAuthController, DbContextOptions<OutbackDbContext>)> CreateControllerAsync(bool consentRequired)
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
                    Name = "Consent web client",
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
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                        {
                            new Claim("sub", SubjectId.ToString()),
                        }, "Test")),
                    },
                },
            };

            return (controller, options);
        }

        private sealed class FakeUserInfoAccessor : IUserInfoAccessor
        {
            public Task<Dictionary<string, string>> GetUserInfoClaims(string subjectId, IEnumerable<string> scopes)
            {
                return Task.FromResult(new Dictionary<string, string>());
            }
        }

        /// <summary>
        /// The consent flow under test never creates a refresh token, so this is never called.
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
