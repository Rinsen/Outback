using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Configuration;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Helpers;
using Rinsen.Outback.JwtTokens;
using Rinsen.Outback.Models;
using Rinsen.Outback.Scopes;
using Xunit;
using AuthorizationCodeGrantModel = Rinsen.Outback.Grants.AuthorizationCodeGrant;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// OIDC-009: the authorization-code grant handler converts an
    /// <see cref="EssentialClaimNotSatisfiedException"/> (an <c>essential</c>
    /// claim that cannot be satisfied for the granted scopes) into an
    /// <c>invalid_request</c> at the token endpoint (OIDC Core §5.5). When the
    /// essential claim is available, the token is issued.
    /// </summary>
    public class TokenClaimsHandlerTests
    {
        private const string ClientId = "TestClient";
        private const string Code = "a-code";
        private const string CodeVerifier = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~";
        private const string RedirectUri = "https://my.domain/signin-oidc";

        [Fact]
        public async Task GetTokenAsync_EssentialClaimUnavailable_ReturnsInvalidRequest()
        {
            // Arrange: the grant requests email as essential, but the user-info
            // claims include no email (the email scope was not granted)
            var handler = CreateHandler(new Dictionary<string, string>());

            // Act
            var response = await handler.GetTokenAsync(CreateTokenModel(), CreateClient(), "https://localhost");

            // Assert: the token endpoint returns invalid_request
            Assert.True(response.IsError);
            Assert.Equal("invalid_request", response.ErrorResponse?.Error);
        }

        [Fact]
        public async Task GetTokenAsync_EssentialClaimAvailable_ReturnsToken()
        {
            // Arrange: the grant requests email as essential, and the user-info
            // claims include email
            var handler = CreateHandler(new Dictionary<string, string>
            {
                { "email", "test@example.com" },
            });

            // Act
            var response = await handler.GetTokenAsync(CreateTokenModel(), CreateClient(), "https://localhost");

            // Assert: the token is issued
            Assert.False(response.IsError);
            Assert.NotNull(response.AccessTokenResponse);
            Assert.NotNull(response.AccessTokenResponse.IdentityToken);
        }

        private static AuthorizationCodeGrantTypeHandler CreateHandler(Dictionary<string, string> userInfoClaims)
        {
            var tokenService = new TokenService(new FakeTokenSigningAccessor(), new FakeUserInfoAccessor(userInfoClaims), new FakeScopeAccessor());
            var grantAccessor = new FakeCodeGrantAccessor(CreateGrant());

            return new AuthorizationCodeGrantTypeHandler(
                new CodeGrantActiveConfigurationAccessor(),
                tokenService,
                grantAccessor,
                new NotUsedRefreshTokenGrantTypeHandler(),
                new RandomStringGenerator(),
                NullLogger<AuthorizationCodeGrantTypeHandler>.Instance);
        }

        private static AuthorizationCodeGrantModel CreateGrant()
        {
            var challengeBytes = SHA256.HashData(Encoding.UTF8.GetBytes(CodeVerifier));
            var codeChallenge = WebEncoders.Base64UrlEncode(challengeBytes);

            return new AuthorizationCodeGrantModel
            {
                ClientId = ClientId,
                SubjectId = "test-user",
                Code = Code,
                CodeChallenge = codeChallenge,
                CodeChallengeMethod = "S256",
                RedirectUri = RedirectUri,
                Scope = "openid email",
                Nonce = "a-nonce",
                Claims = "{\"email\":{\"essential\":true}}",
                Created = DateTimeOffset.UtcNow,
                Expires = DateTimeOffset.UtcNow.AddMinutes(5),
            };
        }

        private static TokenModel CreateTokenModel()
        {
            return new TokenModel
            {
                GrantType = "authorization_code",
                Code = Code,
                CodeVerifier = CodeVerifier,
                RedirectUri = RedirectUri,
            };
        }

        private static Client CreateClient()
        {
            return new Client
            {
                ClientId = ClientId,
                AccessTokenLifetime = 100,
                IdentityTokenLifetime = 300,
                IssueRefreshToken = false,
                IssueIdentityToken = true,
                AddUserInfoClaimsInIdentityToken = true,
                Scopes = new List<string> { "openid", "email" },
            };
        }

        /// <summary>
        /// Returns a preconfigured code grant.
        /// </summary>
        private sealed class FakeCodeGrantAccessor : ICodeGrantAccessor
        {
            private readonly AuthorizationCodeGrantModel _grant;

            public FakeCodeGrantAccessor(AuthorizationCodeGrantModel grant)
            {
                _grant = grant;
            }

            public Task<AuthorizationCodeGrantModel> GetCodeGrantAsync(string code)
            {
                return Task.FromResult(_grant);
            }

            public Task SaveCodeGrantAsync(AuthorizationCodeGrantModel codeGrant)
            {
                throw new NotSupportedException();
            }

            public Task<PersistedGrant?> GetConsentAsync(string clientId, string subjectId, string scope)
            {
                throw new NotSupportedException();
            }

            public Task SaveConsentAsync(PersistedGrant consent)
            {
                throw new NotSupportedException();
            }
        }

        private sealed class FakeTokenSigningAccessor : ITokenSigningAccessor
        {
            public Task<SecurityKeyWithAlgorithm> GetSigningSecurityKey()
            {
                var key = new ECDsaSecurityKey(ECDsa.Create(ECCurve.NamedCurves.nistP256));

                return Task.FromResult(new SecurityKeyWithAlgorithm(key, SecurityAlgorithms.EcdsaSha256));
            }
        }

        private sealed class FakeUserInfoAccessor : IUserInfoAccessor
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

        private sealed class FakeScopeAccessor : IScopeAccessor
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
                };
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
