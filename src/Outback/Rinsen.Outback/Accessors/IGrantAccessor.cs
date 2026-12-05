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

    /// <summary>
    /// OIDC-010: revokes the refresh token identified by <paramref name="refreshToken"/>
    /// on behalf of <paramref name="clientId"/> (RFC 7009). When the token belongs to
    /// the given client it is marked resolved and, per policy, its rotation family is
    /// revoked as well. Returns the grant that was found (so the caller can verify
    /// client ownership and report a mismatch), or null when no grant has that token.
    /// A token that belongs to a different client is returned without being revoked.
    /// </summary>
    Task<RefreshTokenGrant?> RevokeRefreshTokenAsync(string refreshToken, string clientId);
}

public interface IDeviceAuthorizationGrantAccessor
{
    Task<DeviceCodeGrant> GetDeviceAuthorizationGrantAsync(string deviceCode);
    Task SaveDeviceAuthorizationGrantAsync(DeviceCodeGrant deviceAuthorizationGrant);
    Task ResolveDeviceAuthorizationGrantAsync(string deviceCode);
}
