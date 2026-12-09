using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Rinsen.IdentityProvider.Outback.Entities;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;

namespace Rinsen.IdentityProvider.Outback;

public class ClientAccessor : IClientAccessor, IClientSecretRehasher
{
    private readonly OutbackDbContext _outbackDbContext;

    public ClientAccessor(OutbackDbContext outbackDbContext)
    {
        _outbackDbContext = outbackDbContext;
    }

    public async Task RehashClientSecretAsync(string clientId, string oldStored, string newStored)
    {
        var secret = await _outbackDbContext.ClientSecrets
            .FirstOrDefaultAsync(m => m.Client.ClientId == clientId && m.Secret == oldStored && m.Deleted == null);

        if (secret == default)
        {
            return;
        }

        secret.Secret = newStored;
        await _outbackDbContext.SaveChangesAsync();
    }

    public async Task<Client> GetClient(string clientId)
    {
        var outbackClient = await _outbackDbContext.Clients
            .Include(m => m.AllowedCorsOrigins)
            .Include(m => m.ClientClaims)
            .Include(m => m.LoginRedirectUris)
            .Include(m => m.PostLogoutRedirectUris)
            .Include(m => m.BackchannelLogoutUris)
            .Include(m => m.Secrets)
            .Include(m => m.SupportedGrantTypes)
            .Include(m => m.Scopes).ThenInclude(m => m.Scope).SingleOrDefaultAsync(x => x.ClientId == clientId && x.Active == true);

        if (outbackClient == default)
        {
            throw new Exception($"Client {clientId} not found");
        }

        return MapClient(outbackClient);
    }

    public async Task<Client?> FindClientByPostLogoutRedirectUriAsync(string postLogoutRedirectUri)
    {
        var outbackClient = await _outbackDbContext.Clients
            .Include(m => m.AllowedCorsOrigins)
            .Include(m => m.ClientClaims)
            .Include(m => m.LoginRedirectUris)
            .Include(m => m.PostLogoutRedirectUris)
            .Include(m => m.BackchannelLogoutUris)
            .Include(m => m.Secrets)
            .Include(m => m.SupportedGrantTypes)
            .Include(m => m.Scopes).ThenInclude(m => m.Scope)
            .SingleOrDefaultAsync(x => x.Active == true
                && x.PostLogoutRedirectUris.Any(m => m.Deleted == null && m.PostLogoutRedirectUri == postLogoutRedirectUri));

        if (outbackClient == default)
        {
            return null;
        }

        return MapClient(outbackClient);
    }

    private static Client MapClient(OutbackClient outbackClient)
    {
        var client = new Client
        {
            AccessTokenLifetime = outbackClient.AccessTokenLifetime,
            AddUserInfoClaimsInIdentityToken = outbackClient.AddUserInfoClaimsInIdentityToken,
            AllowedCorsOrigins = outbackClient.AllowedCorsOrigins.Where(m => m.Deleted == null).Select(m => m.Origin).ToList(),
            AuthorityCodeLifetime = outbackClient.AuthorityCodeLifetime,
            ClientClaims = outbackClient.ClientClaims.Where(m => m.Deleted == null).Select(m => new ClientClaim { Type = m.Type, Value = m.Value }).ToList(),
            ClientId = outbackClient.ClientId,
            ClientType = outbackClient.ClientType,
            ConsentRequired = outbackClient.ConsentRequired,
            IdentityTokenLifetime = outbackClient.IdentityTokenLifetime,
            IssueIdentityToken = outbackClient.IssueIdentityToken,
            IssueRefreshToken = outbackClient.IssueRefreshToken,
            LoginRedirectUris = outbackClient.LoginRedirectUris.Where(m => m.Deleted == null).Select(m => m.LoginRedirectUri).ToList(),
            PostLogoutRedirectUris = outbackClient.PostLogoutRedirectUris.Where(m => m.Deleted == null).Select(m => m.PostLogoutRedirectUri).ToList(),
            BackchannelLogoutUris = outbackClient.BackchannelLogoutUris.Where(m => m.Deleted == null).Select(m => m.BackchannelLogoutUri).ToList(),
            RequirePushedAuthorizationRequests = outbackClient.RequirePushedAuthorizationRequests,
            RefreshTokenLifetime = outbackClient.RefreshTokenLifetime,
            SaveConsent = outbackClient.SaveConsent,
            SavedConsentLifetime = outbackClient.SavedConsentLifetime,
            Scopes = outbackClient.Scopes.Where(m => m.Deleted == null).Select(m => m.Scope.ScopeName).ToList(),
            ScopeDetails = outbackClient.Scopes.Where(m => m.Deleted == null).Select(m => new ClientScope
            {
                Name = m.Scope.ScopeName,
                DisplayName = m.Scope.DisplayName,
                Description = m.Scope.Description,
            }).ToList(),
            Secrets = outbackClient.Secrets.Where(m => m.Deleted == null).Select(m => m.Secret).ToList(),
            SupportedGrantTypes = outbackClient.SupportedGrantTypes.Where(m => m.Deleted == null).Select(m => m.GrantType).ToList()
        };

        return client;
    }
}
