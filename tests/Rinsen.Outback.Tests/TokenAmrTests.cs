using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.IdentityModel.Tokens;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.JwtTokens;
using AuthorizationCodeGrantModel = Rinsen.Outback.Grants.AuthorizationCodeGrant;
using Rinsen.Outback.Scopes;
using Xunit;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// OIDC-005: the ID token carries <c>amr</c> (OIDC Core §2.5, IANA OAuth
    /// Authentication Method References) — the authentication methods used in
    /// the last end-user authentication (e.g. ["pwd","otp"]), captured at login
    /// and carried on the code grant. When the session did not record any
    /// method, the claim is omitted.
    /// </summary>
    public class TokenAmrTests
    {
        private const string ClientId = "TestClient";

        [Fact]
        public async Task AuthorizationCodeFlow_AmrPresent_IdentityTokenContainsAmrArray()
        {
            // Arrange
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(amr: "pwd otp"), "a-refresh-token", "https://localhost");

            // Assert: the ID token carries amr as a JSON array ["pwd","otp"]
            Assert.NotNull(response.IdentityToken);
            Assert.Equal(new[] { "pwd", "otp" }, ReadAmr(response.IdentityToken));
        }

        [Fact]
        public async Task AuthorizationCodeFlow_AmrSingleMethod_IdentityTokenContainsSingleElementArray()
        {
            // Arrange
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(amr: "pwd"), "a-refresh-token", "https://localhost");

            // Assert: the ID token carries amr as a JSON array ["pwd"]
            Assert.NotNull(response.IdentityToken);
            Assert.Equal(new[] { "pwd" }, ReadAmr(response.IdentityToken));
        }

        [Fact]
        public async Task AuthorizationCodeFlow_AmrEmpty_IdentityTokenOmitsAmr()
        {
            // Arrange
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(amr: string.Empty), "a-refresh-token", "https://localhost");

            // Assert: the ID token omits amr
            Assert.NotNull(response.IdentityToken);
            Assert.False(HasAmr(response.IdentityToken));
        }

        /// <summary>
        /// Decodes the JWT payload (base64url) and returns the <c>amr</c> claim
        /// as a list of strings. Asserts the claim is a JSON array of strings.
        /// </summary>
        private static List<string> ReadAmr(string jwt)
        {
            var doc = ParsePayload(jwt);

            var amr = doc.RootElement.GetProperty("amr");
            Assert.Equal(JsonValueKind.Array, amr.ValueKind);

            return amr.EnumerateArray().Select(m => m.GetString()).ToList();
        }

        private static bool HasAmr(string jwt)
        {
            var doc = ParsePayload(jwt);

            return doc.RootElement.TryGetProperty("amr", out _);
        }

        private static JsonDocument ParsePayload(string jwt)
        {
            var payload = DecodeBase64Url(jwt.Split('.')[1]);

            return JsonDocument.Parse(payload);
        }

        /// <summary>
        /// Decodes a base64url segment (JWT payload) into raw bytes.
        /// </summary>
        private static byte[] DecodeBase64Url(string base64Url)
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

        private static AuthorizationCodeGrantModel CreateGrant(string amr)
        {
            return new AuthorizationCodeGrantModel
            {
                ClientId = ClientId,
                SubjectId = "test-user",
                Code = "a-code",
                Scope = "openid",
                Nonce = "a-nonce",
                Amr = amr,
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
