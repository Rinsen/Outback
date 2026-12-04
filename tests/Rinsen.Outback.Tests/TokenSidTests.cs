using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Helpers;
using Rinsen.Outback.JwtTokens;
using Rinsen.Outback.Scopes;
using Rinsen.Outback.Tests.Helpers;
using Xunit;
using AuthorizationCodeGrantModel = Rinsen.Outback.Grants.AuthorizationCodeGrant;
using RefreshTokenGrantModel = Rinsen.Outback.Grants.RefreshTokenGrant;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// OIDC-007: the ID token carries <c>sid</c> (OIDC Core §2.5, OIDC Session
    /// Management 1.0) — the session identifier, generated at login and stable
    /// for the lifetime of the session. The claim is carried on the code grant
    /// and on rotated refresh-token grants, so a refresh of the ID token keeps
    /// the same <c>sid</c>. When the session did not record one, the claim is
    /// omitted.
    /// </summary>
    public class TokenSidTests
    {
        private const string ClientId = "TestClient";

        [Fact]
        public async Task AuthorizationCodeFlow_SidPresent_IdentityTokenContainsSid()
        {
            // Arrange
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(sessionId: "a-session-id"), "a-refresh-token", "https://localhost");

            // Assert: the ID token carries the sid from the code grant
            Assert.NotNull(response.IdentityToken);
            Assert.Equal("a-session-id", ReadSid(response.IdentityToken));
        }

        [Fact]
        public async Task AuthorizationCodeFlow_SidPresent_NoRefreshToken_IdentityTokenContainsSid()
        {
            // Arrange: a client that issues an ID token without a refresh token
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(issueRefreshToken: false), CreateGrant(sessionId: "a-session-id"), "https://localhost");

            // Assert: the ID token carries the sid from the code grant
            Assert.NotNull(response.IdentityToken);
            Assert.Equal("a-session-id", ReadSid(response.IdentityToken));
        }

        [Fact]
        public async Task RefreshTokenFlow_SidPresent_IdentityTokenContainsSameSid()
        {
            // Arrange: the refresh grant carries the session id of the original
            // session (it was copied when the refresh token was rotated)
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateRefreshGrant(sessionId: "a-session-id"), "a-refresh-token", "https://localhost");

            // Assert: refreshing the ID token keeps the same sid
            Assert.NotNull(response.IdentityToken);
            Assert.Equal("a-session-id", ReadSid(response.IdentityToken));
        }

        [Fact]
        public async Task AuthorizationCodeFlow_SidEmpty_IdentityTokenOmitsSid()
        {
            // Arrange
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(sessionId: string.Empty), "a-refresh-token", "https://localhost");

            // Assert: the ID token omits sid
            Assert.NotNull(response.IdentityToken);
            Assert.False(HasSid(response.IdentityToken));
        }

        [Fact]
        public async Task RefreshTokenFlow_SidEmpty_IdentityTokenOmitsSid()
        {
            // Arrange
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateRefreshGrant(sessionId: string.Empty), "a-refresh-token", "https://localhost");

            // Assert: the ID token omits sid
            Assert.NotNull(response.IdentityToken);
            Assert.False(HasSid(response.IdentityToken));
        }

        [Fact]
        public async Task CreateNewRefreshTokenAsync_CarriesSessionIdForward()
        {
            // Arrange: rotating a refresh token for a session that recorded a sid
            var grantAccessor = new FakeGrantAccessor(grant: null);
            var handler = new RefreshTokenGrantTypeHandler(
                grantAccessor,
                new FakeTokenService(),
                new RandomStringGenerator(),
                NullLogger<RefreshTokenGrantTypeHandler>.Instance);

            // Act
            await handler.CreateNewRefreshTokenAsync(CreateClient(), "openid", "test-user", Guid.NewGuid(), "a-session-id");

            // Assert: the rotated grant keeps the session id, so the sid stays
            // stable across the session
            Assert.NotNull(grantAccessor.SavedGrant);
            Assert.Equal("a-session-id", grantAccessor.SavedGrant.SessionId);
        }

        [Fact]
        public async Task CreateNewRefreshTokenAsync_NoSessionId_StoresEmptySessionId()
        {
            // Arrange: rotating a refresh token for a session that recorded no sid
            var grantAccessor = new FakeGrantAccessor(grant: null);
            var handler = new RefreshTokenGrantTypeHandler(
                grantAccessor,
                new FakeTokenService(),
                new RandomStringGenerator(),
                NullLogger<RefreshTokenGrantTypeHandler>.Instance);

            // Act
            await handler.CreateNewRefreshTokenAsync(CreateClient(), "openid", "test-user", Guid.NewGuid(), string.Empty);

            // Assert: the rotated grant has an empty session id (sid omitted later)
            Assert.NotNull(grantAccessor.SavedGrant);
            Assert.Equal(string.Empty, grantAccessor.SavedGrant.SessionId);
        }

        /// <summary>
        /// Reads the <c>sid</c> claim from the ID token payload.
        /// </summary>
        private static string ReadSid(string jwt)
        {
            var doc = ParsePayload(jwt);

            Assert.True(doc.RootElement.TryGetProperty("sid", out var sid), "sid claim is missing");

            return sid.GetString();
        }

        private static bool HasSid(string jwt)
        {
            var doc = ParsePayload(jwt);

            return doc.RootElement.TryGetProperty("sid", out _);
        }

        private static JsonDocument ParsePayload(string jwt)
        {
            var payload = Base64UrlDecode(jwt.Split('.')[1]);

            return JsonDocument.Parse(payload);
        }

        private static byte[] Base64UrlDecode(string base64Url)
        {
            var base64 = base64Url.Replace('-', '+').Replace('_', '/');

            switch (base64.Length % 4)
            {
                case 2:
                    base64 += "==";
                    break;
                case 3:
                    base64 += "=";
                    break;
            }

            return Convert.FromBase64String(base64);
        }

        private static TokenService CreateTokenService()
        {
            return new TokenService(new FakeTokenSigningAccessor(), new FakeUserInfoAccessor(), new FakeScopeAccessor());
        }

        private static Client CreateClient(bool issueRefreshToken = true)
        {
            return new Client
            {
                ClientId = ClientId,
                AccessTokenLifetime = 100,
                IdentityTokenLifetime = 300,
                IssueRefreshToken = issueRefreshToken,
                IssueIdentityToken = true,
                Scopes = new List<string> { "openid" },
            };
        }

        private static AuthorizationCodeGrantModel CreateGrant(string sessionId)
        {
            return new AuthorizationCodeGrantModel
            {
                ClientId = ClientId,
                SubjectId = "test-user",
                Code = "a-code",
                Scope = "openid",
                Nonce = "a-nonce",
                SessionId = sessionId,
            };
        }

        private static RefreshTokenGrantModel CreateRefreshGrant(string sessionId)
        {
            return new RefreshTokenGrantModel
            {
                ClientId = ClientId,
                SubjectId = "test-user",
                Scope = "openid",
                RefreshToken = "a-refresh-token",
                Created = DateTimeOffset.UtcNow,
                Expires = DateTimeOffset.UtcNow.AddHours(1),
                SessionId = sessionId,
            };
        }

        private class FakeTokenSigningAccessor : ITokenSigningAccessor
        {
            public Task<SecurityKeyWithAlgorithm> GetSigningSecurityKey()
            {
                var key = new ECDsaSecurityKey(ECDsa.Create(ECCurve.NamedCurves.nistP256));

                return Task.FromResult(new SecurityKeyWithAlgorithm(key, SecurityAlgorithms.EcdsaSha256));
            }
        }

        private class FakeUserInfoAccessor : IUserInfoAccessor
        {
            public Task<Dictionary<string, string>> GetUserInfoClaims(string subjectId, IEnumerable<string> scopes)
            {
                return Task.FromResult(new Dictionary<string, string>());
            }
        }

        private class FakeScopeAccessor : IScopeAccessor
        {
            public Task<List<Scope>> GetScopesAsync()
            {
                return Task.FromResult(CreateScopes());
            }

            public Task<List<Scope>> GetScopesAsync(IReadOnlyList<string> scopes)
            {
                return Task.FromResult(CreateScopes());
            }

            private static List<Scope> CreateScopes()
            {
                return new List<Scope>
                {
                    new Scope { ScopeName = "openid", Audience = "https://api.example.com" },
                };
            }
        }
    }
}
