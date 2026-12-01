using System;
using System.Threading.Tasks;
using Rinsen.Outback.Grants;

namespace Rinsen.Outback.Accessors;

public interface ICodeGrantAccessor
{
    Task<AuthorizationCodeGrant> GetCodeGrantAsync(string code);
    Task SaveCodeGrantAsync(AuthorizationCodeGrant codeGrant);

    /// <summary>
    /// Returns the most recent consent (persisted grant) for the client/subject/scope,
    /// or null when the user has not consented to that scope for that client.
    /// </summary>
    Task<PersistedGrant?> GetConsentAsync(string clientId, string subjectId, string scope);

    /// <summary>
    /// Saves the consent for the client/subject/scope. If a consent already exists for
    /// the same client/subject/scope its expiry is refreshed instead of adding a duplicate.
    /// </summary>
    Task SaveConsentAsync(PersistedGrant consent);
}

public interface IRefreshTokenGrantAccessor
{
    Task<RefreshTokenGrant> GetRefreshTokenGrantAsync(string refreshToken);
    Task SaveRefreshTokenGrantAsync(RefreshTokenGrant refreshTokenGrant);
    Task RevokeRefreshTokenFamilyAsync(Guid familyId);
}

public interface IDeviceAuthorizationGrantAccessor
{
    Task<DeviceCodeGrant> GetDeviceAuthorizationGrantAsync(string deviceCode);
    Task SaveDeviceAuthorizationGrantAsync(DeviceCodeGrant deviceAuthorizationGrant);
    Task ResolveDeviceAuthorizationGrantAsync(string deviceCode);
}
