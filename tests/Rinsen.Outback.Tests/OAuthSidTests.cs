using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Rinsen.IdentityProvider.Outback;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback.Claims;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Configuration;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Helpers;
using Rinsen.Outback.Models;
using Xunit;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// OIDC-007: the authorization endpoint captures the session's <c>sid</c>
    /// (session identifier) from the signed-in principal and persists it on the
    /// code grant, so the ID token issued for the code carries the same
    /// <c>sid</c> (OIDC Core §2.5, OIDC Session Management 1.0).
    /// </summary>
    public class OAuthSidTests
    {
        private static readonly Guid SubjectId = Guid.NewGuid();
        private const string ClientId = "SidWebClientId";
        private const string Scope = "openid";
        private const string RedirectUri = "https://my.domain/signin-oidc";
        private const string CodeChallenge = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
        private const string State = "test-state";

        [Fact]
        public async Task Authorize_SessionHasSid_CodeGrantPersistsSid()
        {
            // Arrange: the session principal carries a sid claim
            var (handler, options) = await CreateHandlerAsync();

            var user = CreatePrincipal(sid: "a-session-id");

            // Act
            var code = await handler.CreateCodeAndStoreCodeGrantAsync(CreateClient(), user, CreateAuthorizeModel());

            // Assert: the code grant persisted the session's sid
            await using (var ctx = new OutbackDbContext(options))
            {
                var stored = await ctx.CodeGrants.SingleAsync(m => m.Code == code);
                Assert.Equal("a-session-id", stored.SessionId);
            }
        }

        [Fact]
        public async Task Authorize_SessionHasNoSid_CodeGrantPersistsEmptySid()
        {
            // Arrange: the session principal has no sid claim
            var (handler, options) = await CreateHandlerAsync();

            var user = CreatePrincipal(sid: null);

            // Act
            var code = await handler.CreateCodeAndStoreCodeGrantAsync(CreateClient(), user, CreateAuthorizeModel());

            // Assert: the code grant has an empty sid (the ID token will omit it)
            await using (var ctx = new OutbackDbContext(options))
            {
                var stored = await ctx.CodeGrants.SingleAsync(m => m.Code == code);
                Assert.Null(stored.SessionId);
            }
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

        private static ClaimsPrincipal CreatePrincipal(string? sid)
        {
            var claims = new List<Claim>
            {
                new Claim("sub", SubjectId.ToString()),
            };

            if (sid is not null)
            {
                claims.Add(new Claim(StandardClaims.SessionId, sid));
            }

            return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test"));
        }

        private static Rinsen.Outback.Clients.Client CreateClient()
        {
            return new Rinsen.Outback.Clients.Client
            {
                ClientId = ClientId,
                AuthorityCodeLifetime = 60,
                Scopes = new List<string> { Scope },
            };
        }

        private static async Task<(AuthorizationCodeGrantTypeHandler, DbContextOptions<OutbackDbContext>)> CreateHandlerAsync()
        {
            var options = new DbContextOptionsBuilder<OutbackDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options;

            await using (var context = new OutbackDbContext(options))
            {
                var now = DateTimeOffset.UtcNow;

                var openid = new OutbackScope
                {
                    ScopeName = Scope,
                    DisplayName = "OpenID Connect",
                    Description = "Verify who you are",
                    Enabled = true,
                    Created = now,
                    Updated = now,
                };

                context.Scopes.Add(openid);

                var client = new OutbackClient
                {
                    ClientId = ClientId,
                    Active = true,
                    Name = "Sid web client",
                    ClientType = Rinsen.Outback.Clients.ClientType.Public,
                    ConsentRequired = false,
                    SaveConsent = false,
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
                context.ClientLoginRedirectUris.Add(new OutbackClientLoginRedirectUri { Client = client, LoginRedirectUri = RedirectUri, Created = now, Updated = now });
                context.ClientSupportedGrantTypes.Add(new OutbackClientSupportedGrantType { Client = client, GrantType = "authorization_code", Created = now, Updated = now });

                await context.SaveChangesAsync();
            }

            var sharedContext = new OutbackDbContext(options);
            var grantAccessor = new GrantAccessor(sharedContext);

            var handler = new AuthorizationCodeGrantTypeHandler(
                new CodeGrantActiveConfigurationAccessor(),
                new Rinsen.Outback.Tests.Helpers.FakeTokenService(),
                grantAccessor,
                new NotUsedRefreshTokenGrantTypeHandler(),
                new RandomStringGenerator(),
                NullLogger<AuthorizationCodeGrantTypeHandler>.Instance);

            return (handler, options);
        }

        /// <summary>
        /// The sid flow under test never creates a refresh token, so this is never called.
        /// </summary>
        private sealed class NotUsedRefreshTokenGrantTypeHandler : IRefreshTokenGrantTypeHandler
        {
            public Task<string> CreateNewRefreshTokenAsync(Rinsen.Outback.Clients.Client client, string scope, string subjectId, Guid familyId, string sessionId)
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
