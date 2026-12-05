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
    /// OIDC-009: the <c>claims</c> parameter (OIDC Core §5.5). Requested
    /// claims are included in the ID token when they are available for the
    /// granted scopes; an <c>essential</c> claim that cannot be satisfied is
    /// reported as an <c>invalid_request</c> (the token service throws
    /// <see cref="EssentialClaimNotSatisfiedException"/>). Without a claims
    /// request, all available user-info claims are included (current behavior).
    /// </summary>
    public class TokenClaimsTests
    {
        private const string ClientId = "TestClient";

        [Fact]
        public async Task AuthorizationCodeFlow_ClaimsRequested_IdentityTokenContainsRequestedClaims()
        {
            // Arrange: the user-info claims include email and phone; the client
            // requests only email
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(claims: "{\"email\":{}}"), "a-refresh-token", "https://localhost");

            // Assert: the ID token carries the requested claim and omits the
            // unrequested one
            Assert.NotNull(response.IdentityToken);
            Assert.True(HasClaim(response.IdentityToken, "email"), "email claim is missing");
            Assert.False(HasClaim(response.IdentityToken, "phone_number"), "phone_number claim should be omitted");
        }

        [Fact]
        public async Task AuthorizationCodeFlow_EssentialClaimUnavailable_ThrowsEssentialClaimNotSatisfied()
        {
            // Arrange: the user-info claims include no email (e.g. the email
            // scope was not granted), but the client requests email as
            // essential
            var tokenService = CreateTokenService(new Dictionary<string, string>
            {
                { "phone_number", "+14255551212" },
            });

            // Act + Assert
            var exception = await Assert.ThrowsAsync<EssentialClaimNotSatisfiedException>(
                () => tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(claims: "{\"email\":{\"essential\":true}}"), "a-refresh-token", "https://localhost"));

            Assert.Equal("email", exception.ClaimName);
        }

        [Fact]
        public async Task AuthorizationCodeFlow_EssentialClaimAvailable_IdentityTokenContainsIt()
        {
            // Arrange: the user-info claims include email, and the client
            // requests it as essential
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(claims: "{\"email\":{\"essential\":true}}"), "a-refresh-token", "https://localhost");

            // Assert: the essential claim is present
            Assert.NotNull(response.IdentityToken);
            Assert.True(HasClaim(response.IdentityToken, "email"), "email claim is missing");
        }

        [Fact]
        public async Task AuthorizationCodeFlow_NoClaimsRequest_IncludesAllAvailableClaims()
        {
            // Arrange: no claims parameter — the current behavior includes all
            // available user-info claims
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(claims: string.Empty), "a-refresh-token", "https://localhost");

            // Assert: both available claims are present
            Assert.NotNull(response.IdentityToken);
            Assert.True(HasClaim(response.IdentityToken, "email"), "email claim is missing");
            Assert.True(HasClaim(response.IdentityToken, "phone_number"), "phone_number claim is missing");
        }

        [Fact]
        public async Task AuthorizationCodeFlow_EssentialStandardClaim_Satisfied()
        {
            // Arrange: sub is always present in the ID token, so an essential
            // request for it is satisfied even though it is not a user-info
            // claim
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateGrant(claims: "{\"sub\":{\"essential\":true}}"), "a-refresh-token", "https://localhost");

            // Assert: no error, and sub is present
            Assert.NotNull(response.IdentityToken);
            Assert.True(HasClaim(response.IdentityToken, "sub"), "sub claim is missing");
        }

        [Fact]
        public async Task RefreshTokenFlow_IncludesAllAvailableClaims()
        {
            // Arrange: the refresh flow has no claims request (it is bound to
            // the authorization request), so all available claims are included
            // (consistent with auth_time/amr/acr)
            var tokenService = CreateTokenService();

            // Act
            var response = await tokenService.CreateTokenResponseAsync(CreateClient(), CreateRefreshGrant(), "a-refresh-token", "https://localhost");

            // Assert: all available claims are present
            Assert.NotNull(response.IdentityToken);
            Assert.True(HasClaim(response.IdentityToken, "email"), "email claim is missing");
            Assert.True(HasClaim(response.IdentityToken, "phone_number"), "phone_number claim is missing");
        }

        /// <summary>
        /// True when the ID token payload contains the claim.
        /// </summary>
        private static bool HasClaim(string jwt, string claimName)
        {
            var doc = ParsePayload(jwt);

            return doc.RootElement.TryGetProperty(claimName, out _);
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

        private static TokenService CreateTokenService(Dictionary<string, string>? userInfoClaims = null)
        {
            var claims = userInfoClaims ?? new Dictionary<string, string>
            {
                { "email", "test@example.com" },
                { "phone_number", "+14255551212" },
            };

            return new TokenService(new FakeTokenSigningAccessor(), new FakeUserInfoAccessor(claims), new FakeScopeAccessor());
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
                AddUserInfoClaimsInIdentityToken = true,
                Scopes = new List<string> { "openid", "email", "phone" },
            };
        }

        private static AuthorizationCodeGrantModel CreateGrant(string claims)
        {
            return new AuthorizationCodeGrantModel
            {
                ClientId = ClientId,
                SubjectId = "test-user",
                Code = "a-code",
                Scope = "openid email phone",
                Nonce = "a-nonce",
                Claims = claims,
            };
        }

        private static RefreshTokenGrantModel CreateRefreshGrant()
        {
            return new RefreshTokenGrantModel
            {
                ClientId = ClientId,
                SubjectId = "test-user",
                Scope = "openid email phone",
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
            private readonly Dictionary<string, string> _claims;

            public FakeUserInfoAccessor(Dictionary<string, string> claims)
            {
                _claims = claims;
            }

            public Task<Dictionary<string, string>> GetUserInfoClaims(string subjectId, IEnumerable<string> scopes)
            {
                return Task.FromResult(_claims);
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
                    new Scope { ScopeName = "email", Audience = "https://api.example.com" },
                    new Scope { ScopeName = "phone", Audience = "https://api.example.com" },
                };
            }
        }
    }
}
