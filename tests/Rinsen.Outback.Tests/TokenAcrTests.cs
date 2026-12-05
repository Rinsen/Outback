using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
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
    /// OIDC-008: the ID token carries <c>acr</c> (OIDC Core §2.5) — the
    /// Authentication Context Class reached by the last end-user authentication,
    /// captured at login (e.g. "0" = password, "1" = password + 2FA). The claim
    /// is carried on the code grant and emitted in the ID token. When the
    /// session did not record one, the claim is omitted. The refresh-token flow
    /// has no recorded authentication context class, so its ID token omits
    /// <c>acr</c> (consistent with <c>auth_time</c>/<c>amr</c>).
    /// </summary>
    public class TokenAcrTests
    {
        private const string ClientId = "TestClient";

        [Fact]
        public async Task AuthorizationCodeFlow_AcrPresent_IdentityTokenContainsAcr()
        {
            // Arrange: the code grant recorded the achieved ACR (level 1 = 2FA)
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(acr: "1"), "a-refresh-token", "https://localhost");

            // Assert: the ID token carries the acr from the code grant
            Assert.NotNull(response.IdentityToken);
            Assert.Equal("1", ReadAcr(response.IdentityToken));
        }

        [Fact]
        public async Task AuthorizationCodeFlow_AcrLevel0_IdentityTokenContainsAcr()
        {
            // Arrange: the code grant recorded a level-0 (password-only) ACR
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(acr: "0"), "a-refresh-token", "https://localhost");

            // Assert: the ID token carries the level-0 acr
            Assert.NotNull(response.IdentityToken);
            Assert.Equal("0", ReadAcr(response.IdentityToken));
        }

        [Fact]
        public async Task AuthorizationCodeFlow_AcrEmpty_IdentityTokenOmitsAcr()
        {
            // Arrange: the session did not record an ACR
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(acr: string.Empty), "a-refresh-token", "https://localhost");

            // Assert: the ID token omits acr
            Assert.NotNull(response.IdentityToken);
            Assert.False(HasAcr(response.IdentityToken));
        }

        [Fact]
        public async Task RefreshTokenFlow_IdentityTokenOmitsAcr()
        {
            // Arrange: the refresh flow has no recorded authentication context
            // class, so the ID token omits acr (consistent with auth_time/amr)
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateRefreshGrant(), "a-refresh-token", "https://localhost");

            // Assert: the ID token omits acr
            Assert.NotNull(response.IdentityToken);
            Assert.False(HasAcr(response.IdentityToken));
        }

        /// <summary>
        /// Reads the <c>acr</c> claim from the ID token payload.
        /// </summary>
        private static string ReadAcr(string jwt)
        {
            var doc = ParsePayload(jwt);

            Assert.True(doc.RootElement.TryGetProperty("acr", out var acr), "acr claim is missing");

            return acr.GetString();
        }

        private static bool HasAcr(string jwt)
        {
            var doc = ParsePayload(jwt);

            return doc.RootElement.TryGetProperty("acr", out _);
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

        private static AuthorizationCodeGrantModel CreateGrant(string acr)
        {
            return new AuthorizationCodeGrantModel
            {
                ClientId = ClientId,
                SubjectId = "test-user",
                Code = "a-code",
                Scope = "openid",
                Nonce = "a-nonce",
                Acr = acr,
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
