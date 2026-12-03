using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.IdentityModel.JsonWebTokens;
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
    /// OIDC-004: the ID token carries <c>auth_time</c> (OIDC Core §2.5) — the
    /// time (Unix seconds) of the last end-user authentication, captured at
    /// login and carried on the code grant. When the session did not record an
    /// authentication time, the claim is omitted.
    /// </summary>
    public class TokenAuthTimeTests
    {
        private const string ClientId = "TestClient";
        private static readonly DateTimeOffset AuthTime = DateTimeOffset.FromUnixTimeSeconds(1234567890L);

        [Fact]
        public async Task AuthorizationCodeFlow_AuthTimePresent_IdentityTokenContainsAuthTime()
        {
            // Arrange
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(authTime: AuthTime), "a-refresh-token", "https://localhost");

            // Assert: the ID token carries auth_time with the recorded value (Unix seconds)
            Assert.NotNull(response.IdentityToken);
            var jwt = new JsonWebTokenHandler().ReadJsonWebToken(response.IdentityToken);
            var authTimeClaim = jwt.Claims.Single(c => c.Type == "auth_time");
            Assert.Equal(AuthTime.ToUnixTimeSeconds().ToString(), authTimeClaim.Value);
        }

        [Fact]
        public async Task AuthorizationCodeFlow_AuthTimeNull_IdentityTokenOmitsAuthTime()
        {
            // Arrange
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(authTime: null), "a-refresh-token", "https://localhost");

            // Assert: the ID token omits auth_time
            Assert.NotNull(response.IdentityToken);
            var jwt = new JsonWebTokenHandler().ReadJsonWebToken(response.IdentityToken);
            Assert.DoesNotContain(jwt.Claims, c => c.Type == "auth_time");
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

        private static AuthorizationCodeGrantModel CreateGrant(DateTimeOffset? authTime)
        {
            return new AuthorizationCodeGrantModel
            {
                ClientId = ClientId,
                SubjectId = "test-user",
                Code = "a-code",
                Scope = "openid",
                Nonce = "a-nonce",
                AuthTime = authTime,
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
