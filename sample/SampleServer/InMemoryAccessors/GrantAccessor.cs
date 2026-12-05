using System.Collections.Concurrent;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Grants;

namespace SampleServer.InMemoryAccessors
{
    public class GrantAccessor : ICodeGrantAccessor, IRefreshTokenGrantAccessor, IDeviceAuthorizationGrantAccessor
    {
        private readonly ConcurrentDictionary<string, AuthorizationCodeGrant> _persistedGrants = new();
        private readonly ConcurrentDictionary<string, DeviceCodeGrant> _persistedDeviceAuthorizationGrant = new();

        public Task<AuthorizationCodeGrant> GetCodeGrantAsync(string code)
        {
            var codeGrant = _persistedGrants.GetValueOrDefault(code);

            if (codeGrant == default)
            {
                throw new Exception("CodeGrant not found");
            }

            return Task.FromResult(codeGrant);
        }

        public Task<DeviceCodeGrant> GetDeviceAuthorizationGrantAsync(string deviceCode)
        {
            var deviceGrant = _persistedDeviceAuthorizationGrant.GetValueOrDefault(deviceCode);

            if (deviceGrant == default)
            {
                throw new Exception("Device grant not found");
            }

            return Task.FromResult(deviceGrant);
        }

        public Task<PersistedGrant?> GetConsentAsync(string clientId, string subjectId, string scope)
        {
            throw new NotImplementedException();
        }

        public Task<RefreshTokenGrant> GetRefreshTokenGrantAsync(string refreshToken)
        {
            throw new NotImplementedException();
        }

        public Task SaveCodeGrantAsync(AuthorizationCodeGrant codeGrant)
        {
            _persistedGrants.TryAdd(codeGrant.Code, codeGrant);

            return Task.CompletedTask;
        }

        public Task SaveDeviceAuthorizationGrantAsync(DeviceCodeGrant deviceAuthorizationGrant)
        {
            _persistedDeviceAuthorizationGrant.TryAdd(deviceAuthorizationGrant.DeviceCode, deviceAuthorizationGrant);

            return Task.CompletedTask;
        }

        public Task SaveConsentAsync(PersistedGrant consent)
        {
            throw new NotImplementedException();
        }

        public Task SaveRefreshTokenGrantAsync(RefreshTokenGrant refreshTokenGrant)
        {
            throw new NotImplementedException();
        }

        public Task RevokeRefreshTokenFamilyAsync(Guid familyId)
        {
            throw new NotImplementedException();
        }

        public Task<RefreshTokenGrant?> RevokeRefreshTokenAsync(string refreshToken, string clientId)
        {
            throw new NotImplementedException();
        }

        public Task ResolveDeviceAuthorizationGrantAsync(string deviceCode)
        {
            if (_persistedDeviceAuthorizationGrant.TryGetValue(deviceCode, out var deviceGrant))
            {
                deviceGrant.Resolved = DateTimeOffset.UtcNow;
            }

            return Task.CompletedTask;
        }
    }
}
