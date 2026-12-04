using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.Tokens;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.JwtTokens;
using Rinsen.Outback.Scopes;
using Xunit;
using AuthorizationCodeGrantModel = Rinsen.Outback.Grants.AuthorizationCodeGrant;
using RefreshTokenGrantModel = Rinsen.Outback.Grants.RefreshTokenGrant;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// OIDC-006: the ID token carries <c>at_hash</c> (OIDC Core §2.5) — the
    /// base64url encoding of the left-most half of the SHA-256 hash of the
    /// ASCII access token, binding the ID token to the access token issued
    /// alongside it. The claim is omitted when no access token is present.
    /// </summary>
    public class TokenAtHashTests
    {
        private const string ClientId = "TestClient";

        [Fact]
        public async Task AuthorizationCodeFlow_IdentityTokenContainsAtHashMatchingAccessToken()
        {
            // Arrange
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(), "a-refresh-token", "https://localhost");

            // Assert: at_hash is present and equals the recomputed value
            Assert.NotNull(response.IdentityToken);
            Assert.NotNull(response.AccessToken);
            Assert.Equal(ComputeExpectedAtHash(response.AccessToken), ReadAtHash(response.IdentityToken));
        }

        [Fact]
        public async Task RefreshTokenFlow_IdentityTokenContainsAtHashMatchingAccessToken()
        {
            // Arrange
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateRefreshGrant(), "a-refresh-token", "https://localhost");

            // Assert: at_hash is present and equals the recomputed value
            Assert.NotNull(response.IdentityToken);
            Assert.NotNull(response.AccessToken);
            Assert.Equal(ComputeExpectedAtHash(response.AccessToken), ReadAtHash(response.IdentityToken));
        }

        [Fact]
        public void ComputeAtHash_IsBase64UrlOfLeftHalfOfSha256()
        {
            // Arrange / Act: the at_hash of a known access token
            const string accessToken = "an-access-token-value";
            var expected = ComputeExpectedAtHash(accessToken);

            // Assert: it is 16 bytes (half of SHA-256's 32) and base64url encoded
            var decoded = Base64UrlDecode(expected);
            Assert.Equal(16, decoded.Length);
            Assert.Equal(expected, WebEncoders.Base64UrlEncode(decoded));
        }

        /// <summary>
        /// Recomputes the <c>at_hash</c> exactly as OIDC Core §2.5 defines it:
        /// base64url(left half of SHA-256(ASCII(access_token))).
        /// </summary>
        private static string ComputeExpectedAtHash(string accessToken)
        {
            var hash = SHA256.HashData(Encoding.ASCII.GetBytes(accessToken));

            return WebEncoders.Base64UrlEncode(hash.AsSpan(0, hash.Length / 2).ToArray());
        }

        /// <summary>
        /// Reads the <c>at_hash</c> claim from the ID token payload.
        /// </summary>
        private static string ReadAtHash(string jwt)
        {
            var doc = ParsePayload(jwt);

            Assert.True(doc.RootElement.TryGetProperty("at_hash", out var atHash), "at_hash claim is missing");

            return atHash.GetString();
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

        private static Client CreateClient()
        {
            return new Client
            {
                ClientId = ClientId,
                AccessTokenLifetime = 100,
                IdentityTokenLifetime = 300,
                IssueRefreshToken = true,
                IssueIdentityToken = true,
                Scopes = new List<string> { "openid" },
            };
        }

        private static AuthorizationCodeGrantModel CreateGrant()
        {
            return new AuthorizationCodeGrantModel
            {
                ClientId = ClientId,
                SubjectId = "test-user",
                Code = "a-code",
                Scope = "openid",
                Nonce = "a-nonce",
            };
        }

        private static RefreshTokenGrantModel CreateRefreshGrant()
        {
            return new RefreshTokenGrantModel
            {
                ClientId = ClientId,
                SubjectId = "test-user",
                Scope = "openid",
                RefreshToken = "a-refresh-token",
                Created = DateTimeOffset.UtcNow,
                Expires = DateTimeOffset.UtcNow.AddHours(1),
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
