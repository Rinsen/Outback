using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Rinsen.IdentityProvider.Outback;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Controllers;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Helpers;
using Rinsen.Outback.Models;
using Rinsen.Outback.Tests.Helpers;
using Xunit;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// OIDC-010: the token revocation endpoint (RFC 7009). A client authenticates
    /// and submits a token to revoke. Revoking a refresh token marks the grant (and,
    /// per policy, its rotation family) as resolved so it can no longer be used.
    /// Per RFC 7009 §2.1 an unknown or already-revoked token is answered with
    /// <c>200</c>; a token belonging to a different client is rejected with
    /// <c>400</c>.
    /// </summary>
    public class OAuthRevokeTests
    {
        private static readonly Guid SubjectId = Guid.NewGuid();
        private const string ClientId = "RevokeWebClientId";
        private const string OtherClientId = "OtherClientId";
        private const string RefreshToken = "a-refresh-token-value";

        private static readonly Guid FamilyId = Guid.NewGuid();

        [Fact]
        public async Task Revoke_ValidToken_Returns200_AndSubsequentRefreshFails()
        {
            // Arrange
            var (controller, refreshHandler, client) = await CreateControllerAsync();

            // Act: revoke the token
            var result = await controller.Revoke(CreateRevokeModel(RefreshToken, ClientId));

            // Assert: 200 (revoked)
            Assert.IsType<OkResult>(result);

            // Assert: the grant is now resolved, so a subsequent refresh fails
            var refreshResult = await refreshHandler.GetTokenAsync(CreateTokenModel(RefreshToken), client, "https://localhost");

            Assert.True(refreshResult.IsError);
            Assert.NotNull(refreshResult.ErrorResponse);
            Assert.Equal(ErrorResponses.InvalidGrant, refreshResult.ErrorResponse!.Error);
        }

        [Fact]
        public async Task Revoke_AlreadyRevokedToken_Returns200()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync();

            // Act: revoke the same token twice
            var first = await controller.Revoke(CreateRevokeModel(RefreshToken, ClientId));
            var second = await controller.Revoke(CreateRevokeModel(RefreshToken, ClientId));

            // Assert: both succeed (RFC 7009 §2.1: already-revoked → 200)
            Assert.IsType<OkResult>(first);
            Assert.IsType<OkResult>(second);
        }

        [Fact]
        public async Task Revoke_WrongClient_Returns400()
        {
            // Arrange: the token belongs to ClientId; a different client tries to revoke it
            var (controller, _, _) = await CreateControllerAsync();

            // Act
            var result = await controller.Revoke(CreateRevokeModel(RefreshToken, OtherClientId));

            // Assert: rejected with 400
            var badRequest = Assert.IsType<BadRequestObjectResult>(result);
            var error = Assert.IsType<ErrorResponse>(badRequest.Value);
            Assert.Equal(ErrorResponses.InvalidGrant, error.Error);
        }

        [Fact]
        public async Task Revoke_UnknownToken_Returns200()
        {
            // Arrange
            var (controller, _, _) = await CreateControllerAsync();

            // Act: revoke a token that does not exist
            var result = await controller.Revoke(CreateRevokeModel("a-token-that-does-not-exist", ClientId));

            // Assert: 200 (RFC 7009 §2.1: unrecognized token → 200)
            Assert.IsType<OkResult>(result);
        }

        private static RevokeModel CreateRevokeModel(string token, string clientId)
        {
            return new RevokeModel
            {
                Token = token,
                TokenTypeHint = "refresh_token",
                ClientId = clientId,
            };
        }

        private static TokenModel CreateTokenModel(string refreshToken)
        {
            return new TokenModel
            {
                GrantType = "refresh_token",
                RefreshToken = refreshToken,
            };
        }

        private static async Task<(OAuthController, RefreshTokenGrantTypeHandler, Client)> CreateControllerAsync()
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

                context.Scopes.Add(openid);

                var owner = new OutbackClient
                {
                    ClientId = ClientId,
                    Active = true,
                    Name = "Revoke web client",
                    ClientType = ClientType.Public,
                    ConsentRequired = false,
                    SaveConsent = true,
                    SavedConsentLifetime = 60,
                    AuthorityCodeLifetime = 60,
                    AccessTokenLifetime = 3600,
                    RefreshTokenLifetime = 3600,
                    IssueRefreshToken = true,
                    IssueIdentityToken = true,
                    Created = now,
                    Updated = now,
                };

                var other = new OutbackClient
                {
                    ClientId = OtherClientId,
                    Active = true,
                    Name = "Other client",
                    ClientType = ClientType.Public,
                    ConsentRequired = false,
                    SaveConsent = true,
                    SavedConsentLifetime = 60,
                    AuthorityCodeLifetime = 60,
                    AccessTokenLifetime = 3600,
                    RefreshTokenLifetime = 3600,
                    IssueRefreshToken = true,
                    IssueIdentityToken = true,
                    Created = now,
                    Updated = now,
                };

                context.Clients.Add(owner);
                context.Clients.Add(other);
                await context.SaveChangesAsync();

                context.ClientScopes.Add(new OutbackClientScope { Client = owner, Scope = openid, Created = now, Updated = now });
                context.ClientScopes.Add(new OutbackClientScope { Client = other, Scope = openid, Created = now, Updated = now });
                context.ClientSupportedGrantTypes.Add(new OutbackClientSupportedGrantType { Client = owner, GrantType = "refresh_token", Created = now, Updated = now });
                context.ClientSupportedGrantTypes.Add(new OutbackClientSupportedGrantType { Client = other, GrantType = "refresh_token", Created = now, Updated = now });

                await context.SaveChangesAsync();
            }

            var sharedContext = new OutbackDbContext(options);

            var grantAccessor = new GrantAccessor(sharedContext);

            // Seed an active refresh token grant owned by ClientId.
            await grantAccessor.SaveRefreshTokenGrantAsync(new RefreshTokenGrant
            {
                ClientId = ClientId,
                SubjectId = SubjectId.ToString(),
                RefreshToken = RefreshToken,
                Scope = "openid",
                Created = DateTimeOffset.UtcNow.AddHours(-2),
                Expires = DateTimeOffset.UtcNow.AddHours(1),
                FamilyId = FamilyId,
            });

            var clientAccessor = new ClientAccessor(sharedContext);
            var clientService = new Rinsen.Outback.Clients.ClientService(clientAccessor, NullLogger<Rinsen.Outback.Clients.ClientService>.Instance);

            var refreshHandler = new RefreshTokenGrantTypeHandler(
                grantAccessor,
                new FakeTokenService(),
                new RandomStringGenerator(),
                NullLogger<RefreshTokenGrantTypeHandler>.Instance);

            var httpContext = new DefaultHttpContext();

            var controller = new OAuthController(
                clientService,
                new IGrantTypeHandler[] { refreshHandler },
                NullLogger<OAuthController>.Instance,
                new FakeUserInfoAccessor(),
                grantAccessor,
                new NoOpBackchannelLogoutNotifier(),
                new InMemoryPushedAuthorizationRequestStore())
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = httpContext,
                },
            };

            var client = new Client
            {
                ClientId = ClientId,
                RefreshTokenLifetime = 3600,
            };

            return (controller, refreshHandler, client);
        }

        private sealed class FakeUserInfoAccessor : IUserInfoAccessor
        {
            public Task<Dictionary<string, string>> GetUserInfoClaims(string subjectId, IEnumerable<string> scopes)
            {
                return Task.FromResult(new Dictionary<string, string>());
            }
        }
    }
}
