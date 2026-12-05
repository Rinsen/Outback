using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Configuration;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Helpers;
using Rinsen.Outback.Models;
using Rinsen.Outback.Tests.Helpers;
using Xunit;
using CodeGrant = Rinsen.Outback.Grants.AuthorizationCodeGrant;

namespace Rinsen.Outback.Tests
{
    /// <summary>
    /// OIDC-001: the consent flow. A client with ConsentRequired must present a consent
    /// screen the first time; once the user has consented (and the client saves consent)
    /// the code is issued without prompting again. Expired consents re-prompt.
    /// </summary>
    public class AuthorizationCodeConsent
    {
        private const string ClientId = "ConsentClient";
        private const string SubjectId = "11111111-2222-3333-4444-555555555555";
        private const string Scope = "openid profile";

        [Fact]
        public async Task GetCodeForExistingConsent_ValidConsent_ReturnsCode()
        {
            // Arrange: a valid (unexpired) consent exists for the client/subject/scope
            var consent = new PersistedGrant
            {
                ClientId = ClientId,
                SubjectId = SubjectId,
                Scope = Scope,
                Created = DateTimeOffset.UtcNow.AddMinutes(-5),
                Expires = DateTimeOffset.UtcNow.AddMinutes(60),
            };

            var accessor = new ConsentGrantAccessor(existingConsent: consent);
            var handler = CreateHandler(accessor);

            // Act
            var code = await handler.GetCodeForExistingConsentAsync(CreateClient(), CreateUser(), CreateModel());

            // Assert: a code was issued and a code grant was stored
            Assert.False(string.IsNullOrEmpty(code));
            Assert.NotNull(accessor.SavedCodeGrant);
            Assert.Equal(SubjectId, accessor.SavedCodeGrant!.SubjectId);
        }

        [Fact]
        public async Task GetCodeForExistingConsent_NoConsent_ReturnsEmpty()
        {
            // Arrange: no consent exists
            var accessor = new ConsentGrantAccessor(existingConsent: null);
            var handler = CreateHandler(accessor);

            // Act
            var code = await handler.GetCodeForExistingConsentAsync(CreateClient(), CreateUser(), CreateModel());

            // Assert: no code, no grant — the caller must present the consent screen
            Assert.Equal(string.Empty, code);
            Assert.Null(accessor.SavedCodeGrant);
        }

        [Fact]
        public async Task GetCodeForExistingConsent_ExpiredConsent_ReturnsEmpty()
        {
            // Arrange: the consent exists but has expired
            var consent = new PersistedGrant
            {
                ClientId = ClientId,
                SubjectId = SubjectId,
                Scope = Scope,
                Created = DateTimeOffset.UtcNow.AddHours(-2),
                Expires = DateTimeOffset.UtcNow.AddMinutes(-5),
            };

            var accessor = new ConsentGrantAccessor(existingConsent: consent);
            var handler = CreateHandler(accessor);

            // Act
            var code = await handler.GetCodeForExistingConsentAsync(CreateClient(), CreateUser(), CreateModel());

            // Assert: an expired consent re-prompts
            Assert.Equal(string.Empty, code);
            Assert.Null(accessor.SavedCodeGrant);
        }

        [Fact]
        public async Task SaveConsent_ClientSavesConsent_PersistsConsent()
        {
            // Arrange
            var accessor = new ConsentGrantAccessor(existingConsent: null);
            var handler = CreateHandler(accessor);
            var client = CreateClient(saveConsent: true, savedConsentLifetimeMinutes: 60);

            // Act
            await handler.SaveConsentAsync(client, CreateUser(), CreateModel());

            // Assert: the consent was saved with the requested scope and a future expiry
            Assert.NotNull(accessor.SavedConsent);
            Assert.Equal(ClientId, accessor.SavedConsent!.ClientId);
            Assert.Equal(SubjectId, accessor.SavedConsent.SubjectId);
            Assert.Equal(Scope, accessor.SavedConsent.Scope);
            Assert.True(accessor.SavedConsent.Expires > DateTimeOffset.UtcNow);
        }

        [Fact]
        public async Task SaveConsent_ClientDoesNotSaveConsent_DoesNotPersist()
        {
            // Arrange
            var accessor = new ConsentGrantAccessor(existingConsent: null);
            var handler = CreateHandler(accessor);
            var client = CreateClient(saveConsent: false);

            // Act
            await handler.SaveConsentAsync(client, CreateUser(), CreateModel());

            // Assert: nothing was persisted (the client always prompts)
            Assert.Null(accessor.SavedConsent);
        }

        private static AuthorizationCodeGrantTypeHandler CreateHandler(ConsentGrantAccessor accessor)
        {
            return new AuthorizationCodeGrantTypeHandler(
                new CodeGrantActiveConfigurationAccessor(),
                new FakeTokenService(),
                accessor,
                new NotUsedRefreshTokenGrantTypeHandler(),
                new RandomStringGenerator(),
                NullLogger<AuthorizationCodeGrantTypeHandler>.Instance);
        }

        private static Client CreateClient(bool saveConsent = false, int savedConsentLifetimeMinutes = 60)
        {
            return new Client
            {
                ClientId = ClientId,
                ConsentRequired = true,
                SaveConsent = saveConsent,
                SavedConsentLifetime = savedConsentLifetimeMinutes,
                AuthorityCodeLifetime = 60,
                Scopes = Scope.Split(' ').ToList(),
            };
        }

        private static ClaimsPrincipal CreateUser()
        {
            var identity = new ClaimsIdentity(new[]
            {
                new Claim("sub", SubjectId),
            }, "test");

            return new ClaimsPrincipal(identity);
        }

        private static AuthorizeModel CreateModel()
        {
            return new AuthorizeModel
            {
                ClientId = ClientId,
                CodeChallenge = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-._~",
                CodeChallengeMethod = "S256",
                RedirectUri = "https://my.domain/signin-oidc",
                ResponseType = "code",
                Scope = Scope,
                State = "test-state",
            };
        }

        /// <summary>
        /// A consent-aware grant accessor: returns a canned consent from
        /// <see cref="GetConsentAsync"/> and records any saved consent / code grant.
        /// </summary>
        private sealed class ConsentGrantAccessor : ICodeGrantAccessor, IRefreshTokenGrantAccessor, IDeviceAuthorizationGrantAccessor
        {
            private readonly PersistedGrant? _existingConsent;

            public ConsentGrantAccessor(PersistedGrant? existingConsent)
            {
                _existingConsent = existingConsent;
            }

            public PersistedGrant? SavedConsent { get; private set; }
            public CodeGrant? SavedCodeGrant { get; private set; }

            public Task<PersistedGrant?> GetConsentAsync(string clientId, string subjectId, string scope)
            {
                // Only return the canned consent when it matches the requested scope,
                // mirroring the real accessor's scope filtering.
                if (_existingConsent is not null && _existingConsent.Scope == scope)
                {
                    return Task.FromResult<PersistedGrant?>(_existingConsent);
                }

                return Task.FromResult<PersistedGrant?>(null);
            }

            public Task SaveConsentAsync(PersistedGrant consent)
            {
                SavedConsent = consent;

                return Task.CompletedTask;
            }

            public Task SaveCodeGrantAsync(CodeGrant codeGrant)
            {
                SavedCodeGrant = codeGrant;

                return Task.CompletedTask;
            }

            public Task<CodeGrant> GetCodeGrantAsync(string code) => throw new NotSupportedException();

            public Task<RefreshTokenGrant> GetRefreshTokenGrantAsync(string refreshToken) => throw new NotSupportedException();

            public Task SaveRefreshTokenGrantAsync(RefreshTokenGrant refreshTokenGrant) => throw new NotSupportedException();

            public Task RevokeRefreshTokenFamilyAsync(Guid familyId) => throw new NotSupportedException();

            public Task<RefreshTokenGrant?> RevokeRefreshTokenAsync(string refreshToken, string clientId) => throw new NotSupportedException();

            public Task<DeviceCodeGrant> GetDeviceAuthorizationGrantAsync(string deviceCode) => throw new NotSupportedException();

            public Task SaveDeviceAuthorizationGrantAsync(DeviceCodeGrant deviceAuthorizationGrant) => throw new NotSupportedException();

            public Task ResolveDeviceAuthorizationGrantAsync(string deviceCode) => throw new NotSupportedException();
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
