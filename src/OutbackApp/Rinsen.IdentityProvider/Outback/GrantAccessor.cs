using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Grants;

namespace Rinsen.IdentityProvider.Outback;


public class GrantAccessor : ICodeGrantAccessor, IRefreshTokenGrantAccessor, IDeviceAuthorizationGrantAccessor
{
    private readonly OutbackDbContext _outbackDbContext;

    public GrantAccessor(OutbackDbContext outbackDbContext)
    {
        _outbackDbContext = outbackDbContext;
    }

    public async Task<AuthorizationCodeGrant> GetCodeGrantAsync(string code)
    {
        var outbackCodeGrant = await _outbackDbContext.CodeGrants.Include(m => m.Client).SingleOrDefaultAsync(m => m.Code == code && m.Resolved == null);

        if (outbackCodeGrant == default)
        {
            throw new Exception($"Code grant not found for code {code}");
        }

        if (outbackCodeGrant.Client is null)
        {
            throw new Exception($"No client found for code {code}");
        }

        outbackCodeGrant.Resolved = DateTimeOffset.Now;
        await _outbackDbContext.SaveChangesAsync();

        return new AuthorizationCodeGrant
        {
            ClientId = outbackCodeGrant.Client.ClientId,
            Code = outbackCodeGrant.Code,
            CodeChallenge = outbackCodeGrant.CodeChallenge,
            CodeChallengeMethod = outbackCodeGrant.CodeChallengeMethod,
            Created = outbackCodeGrant.Created,
            Expires = outbackCodeGrant.Expires,
            Nonce = outbackCodeGrant.Nonce,
            RedirectUri = outbackCodeGrant.RedirectUri,
            Scope = outbackCodeGrant.Scope,
            State = outbackCodeGrant.State,
            FamilyId = outbackCodeGrant.FamilyId,
            SubjectId = outbackCodeGrant.SubjectId.ToString(),
            AuthTime = outbackCodeGrant.AuthTime,
            Amr = outbackCodeGrant.Amr ?? string.Empty,
            SessionId = outbackCodeGrant.SessionId ?? string.Empty,
            Acr = outbackCodeGrant.Acr ?? string.Empty,
            Claims = outbackCodeGrant.Claims ?? string.Empty,
        };
    }

    public async Task<DeviceCodeGrant> GetDeviceAuthorizationGrantAsync(string deviceCode)
    {
        // Look up the grant regardless of its resolved state so that reuse of an
        // already-redeemed device code can be detected (RFC 8628 §3.2).
        var outbackDeviceAuthorizationGrant = await _outbackDbContext.DeviceAuthorizationGrants.Include(m => m.Client).SingleOrDefaultAsync(m => m.DeviceCode == deviceCode);

        if (outbackDeviceAuthorizationGrant == default)
        {
            throw new Exception("Device authorization grant not found");
        }

        if (outbackDeviceAuthorizationGrant.Client is null)
        {
            throw new Exception("No client found for device authorization grant");
        }

        return new DeviceCodeGrant
        {
            ClientId = outbackDeviceAuthorizationGrant.Client.ClientId,
            SubjectId = outbackDeviceAuthorizationGrant.SubjectId == Guid.Empty ? null : outbackDeviceAuthorizationGrant.SubjectId.ToString(),
            AccessIsRejected = outbackDeviceAuthorizationGrant.AccessIsRejected,
            DeviceCode = outbackDeviceAuthorizationGrant.DeviceCode,
            UserCode = outbackDeviceAuthorizationGrant.UserCode,
            Scope = outbackDeviceAuthorizationGrant.Scope,
            UserCodeExpiration = outbackDeviceAuthorizationGrant.UserCodeExpiration,
            Interval = outbackDeviceAuthorizationGrant.Interval,
            Resolved = outbackDeviceAuthorizationGrant.Resolved,
        };
    }

    public async Task<PersistedGrant?> GetConsentAsync(string clientId, string subjectId, string scope)
    {
        var subjectIdGuid = Guid.Parse(subjectId);

        // A user may have consented more than once (re-authorized), so return the most
        // recent consent for the client/subject/scope rather than assuming a single row.
        var outbackPersistedGrant = await _outbackDbContext.PersistedGrants
            .Include(m => m.Client)
            .Where(m => m.Client.ClientId == clientId && m.SubjectId == subjectIdGuid && m.Scope == scope)
            .OrderByDescending(m => m.Created)
            .FirstOrDefaultAsync();

        if (outbackPersistedGrant == default || outbackPersistedGrant.Client is null)
        {
            return null;
        }

        return new PersistedGrant
        {
            ClientId = outbackPersistedGrant.Client.ClientId,
            Created = outbackPersistedGrant.Created,
            Expires = outbackPersistedGrant.Expires,
            Scope = outbackPersistedGrant.Scope,
            SubjectId = outbackPersistedGrant.SubjectId.ToString()
        };
    }

    public async Task<RefreshTokenGrant> GetRefreshTokenGrantAsync(string refreshToken)
    {
        // Look up the grant regardless of its resolved state so that reuse of an
        // already-consumed token can be detected (RFC 9700 §10.5).
        var outbackRefreshTokenGrant = await _outbackDbContext.RefreshTokenGrants.Include(m => m.Client).SingleOrDefaultAsync(m => m.RefreshToken == refreshToken);

        if (outbackRefreshTokenGrant == default)
        {
            throw new Exception("Refresh token not found");
        }

        if (outbackRefreshTokenGrant.Client is null)
        {
            throw new Exception("No client found for persisted grant");
        }

        var wasResolved = outbackRefreshTokenGrant.Resolved;

        if (wasResolved is null)
        {
            outbackRefreshTokenGrant.Resolved = DateTimeOffset.Now;
            await _outbackDbContext.SaveChangesAsync();
        }

        return new RefreshTokenGrant
        {
            ClientId = outbackRefreshTokenGrant.Client.ClientId,
            Created = outbackRefreshTokenGrant.Created,
            Expires = outbackRefreshTokenGrant.Expires,
            Scope = outbackRefreshTokenGrant.Scope,
            SubjectId = outbackRefreshTokenGrant.SubjectId.ToString(),
            RefreshToken = outbackRefreshTokenGrant.RefreshToken,
            FamilyId = outbackRefreshTokenGrant.FamilyId,
            Resolved = wasResolved,
            SessionId = outbackRefreshTokenGrant.SessionId ?? string.Empty,
        };
    }

    public async Task RevokeRefreshTokenFamilyAsync(Guid familyId)
    {
        var familyGrants = await _outbackDbContext.RefreshTokenGrants.Where(m => m.FamilyId == familyId).ToListAsync();

        foreach (var grant in familyGrants)
        {
            grant.Resolved = DateTimeOffset.Now;
        }

        await _outbackDbContext.SaveChangesAsync();
    }

    public async Task<RefreshTokenGrant?> RevokeRefreshTokenAsync(string refreshToken, string clientId)
    {
        // Look the grant up by token value without consuming it, so ownership can be
        // verified before anything is revoked (RFC 7009).
        var outbackRefreshTokenGrant = await _outbackDbContext.RefreshTokenGrants.Include(m => m.Client).SingleOrDefaultAsync(m => m.RefreshToken == refreshToken);

        if (outbackRefreshTokenGrant == default || outbackRefreshTokenGrant.Client is null)
        {
            return null;
        }

        var grantClientId = outbackRefreshTokenGrant.Client.ClientId;

        // Only the owning client may revoke the token. When it belongs to a
        // different client, return it untouched so the caller can reject the
        // request (matching the refresh flow's client-ownership check).
        if (!string.Equals(grantClientId, clientId, StringComparison.Ordinal))
        {
            return ToRefreshTokenGrant(outbackRefreshTokenGrant);
        }

        // The owning client revokes the token: mark it resolved (preserving an
        // existing resolution time) and, per policy, revoke its rotation family.
        outbackRefreshTokenGrant.Resolved ??= DateTimeOffset.Now;

        if (outbackRefreshTokenGrant.FamilyId != Guid.Empty)
        {
            var familyGrants = await _outbackDbContext.RefreshTokenGrants.Where(m => m.FamilyId == outbackRefreshTokenGrant.FamilyId).ToListAsync();

            foreach (var grant in familyGrants)
            {
                grant.Resolved ??= DateTimeOffset.Now;
            }
        }

        await _outbackDbContext.SaveChangesAsync();

        return ToRefreshTokenGrant(outbackRefreshTokenGrant);
    }

    private static RefreshTokenGrant ToRefreshTokenGrant(OutbackRefreshTokenGrant outbackRefreshTokenGrant)
    {
        return new RefreshTokenGrant
        {
            ClientId = outbackRefreshTokenGrant.Client!.ClientId,
            Created = outbackRefreshTokenGrant.Created,
            Expires = outbackRefreshTokenGrant.Expires,
            Scope = outbackRefreshTokenGrant.Scope,
            SubjectId = outbackRefreshTokenGrant.SubjectId.ToString(),
            RefreshToken = outbackRefreshTokenGrant.RefreshToken,
            FamilyId = outbackRefreshTokenGrant.FamilyId,
            Resolved = outbackRefreshTokenGrant.Resolved,
            SessionId = outbackRefreshTokenGrant.SessionId ?? string.Empty,
        };
    }

    public async Task SaveCodeGrantAsync(AuthorizationCodeGrant codeGrant)
    {
        var clientIntId = await _outbackDbContext.Clients.Where(m => m.ClientId == codeGrant.ClientId).Select(m => m.Id).SingleAsync();

        var outbackCodeGrant = new OutbackCodeGrant
        {
            ClientId = clientIntId,
            Code = codeGrant.Code,
            CodeChallenge = codeGrant.CodeChallenge,
            CodeChallengeMethod = codeGrant.CodeChallengeMethod,
            Created = codeGrant.Created,
            Expires = codeGrant.Expires,
            Nonce = codeGrant.Nonce,
            RedirectUri = codeGrant.RedirectUri,
            Scope = codeGrant.Scope,
            State = codeGrant.State,
            SubjectId = Guid.Parse(codeGrant.SubjectId),
            FamilyId = codeGrant.FamilyId,
            AuthTime = codeGrant.AuthTime,
            Amr = string.IsNullOrEmpty(codeGrant.Amr) ? null : codeGrant.Amr,
            SessionId = string.IsNullOrEmpty(codeGrant.SessionId) ? null : codeGrant.SessionId,
            Acr = string.IsNullOrEmpty(codeGrant.Acr) ? null : codeGrant.Acr,
            Claims = string.IsNullOrEmpty(codeGrant.Claims) ? null : codeGrant.Claims,
        };

        await _outbackDbContext.CodeGrants.AddAsync(outbackCodeGrant);

        await _outbackDbContext.SaveChangesAsync();
    }

    public async Task SaveDeviceAuthorizationGrantAsync(DeviceCodeGrant deviceAuthorizationGrant)
    {
        var clientIntId = await _outbackDbContext.Clients.Where(m => m.ClientId == deviceAuthorizationGrant.ClientId).Select(m => m.Id).SingleAsync();

        await _outbackDbContext.DeviceAuthorizationGrants.AddAsync(new OutbackDeviceAuthorizationGrant
        {
            ClientId = clientIntId,
            Created = DateTimeOffset.UtcNow,
            AccessIsRejected = deviceAuthorizationGrant.AccessIsRejected,
            DeviceCode = deviceAuthorizationGrant.DeviceCode,
            UserCode = deviceAuthorizationGrant.UserCode,
            Scope = deviceAuthorizationGrant.Scope,
            SubjectId = string.IsNullOrEmpty(deviceAuthorizationGrant.SubjectId) ? Guid.Empty : Guid.Parse(deviceAuthorizationGrant.SubjectId),
            UserCodeExpiration = deviceAuthorizationGrant.UserCodeExpiration,
            Interval = deviceAuthorizationGrant.Interval,
        });

        await _outbackDbContext.SaveChangesAsync();
    }

    public async Task ResolveDeviceAuthorizationGrantAsync(string deviceCode)
    {
        var outbackDeviceAuthorizationGrant = await _outbackDbContext.DeviceAuthorizationGrants.SingleOrDefaultAsync(m => m.DeviceCode == deviceCode);

        if (outbackDeviceAuthorizationGrant == default)
        {
            throw new Exception("Device authorization grant not found");
        }

        outbackDeviceAuthorizationGrant.Resolved = DateTimeOffset.Now;

        await _outbackDbContext.SaveChangesAsync();
    }

    public async Task SaveConsentAsync(PersistedGrant consent)
    {
        var clientIntId = await _outbackDbContext.Clients.Where(m => m.ClientId == consent.ClientId).Select(m => m.Id).SingleAsync();
        var subjectIdGuid = Guid.Parse(consent.SubjectId);

        // Upsert: if the user already consented to this scope for this client, refresh the
        // expiry of the most recent consent instead of accumulating duplicate rows.
        var existing = await _outbackDbContext.PersistedGrants
            .Where(m => m.ClientId == clientIntId && m.SubjectId == subjectIdGuid && m.Scope == consent.Scope)
            .OrderByDescending(m => m.Created)
            .FirstOrDefaultAsync();

        if (existing is not null)
        {
            existing.Expires = consent.Expires;

            await _outbackDbContext.SaveChangesAsync();

            return;
        }

        await _outbackDbContext.PersistedGrants.AddAsync(new OutbackPersistedGrant
        {
            ClientId = clientIntId,
            Expires = consent.Expires,
            Scope = consent.Scope,
            SubjectId = subjectIdGuid,
        });

        await _outbackDbContext.SaveChangesAsync();
    }

    public async Task SaveRefreshTokenGrantAsync(RefreshTokenGrant refreshTokenGrant)
    {
        var clientIntId = await _outbackDbContext.Clients.Where(m => m.ClientId == refreshTokenGrant.ClientId).Select(m => m.Id).SingleAsync();

        await _outbackDbContext.RefreshTokenGrants.AddAsync(new OutbackRefreshTokenGrant
        {
            ClientId = clientIntId,
            Created = refreshTokenGrant.Created,
            Expires = refreshTokenGrant.Expires,
            RefreshToken = refreshTokenGrant.RefreshToken,
            Scope = refreshTokenGrant.Scope,
            SubjectId = Guid.Parse(refreshTokenGrant.SubjectId),
            FamilyId = refreshTokenGrant.FamilyId,
            SessionId = string.IsNullOrEmpty(refreshTokenGrant.SessionId) ? null : refreshTokenGrant.SessionId,
        });

        await _outbackDbContext.SaveChangesAsync();
    }
}
