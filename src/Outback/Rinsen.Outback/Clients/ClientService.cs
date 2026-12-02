using System;
using System.Linq;
using System.Security;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Helpers;

namespace Rinsen.Outback.Clients;

internal class ClientService : IClientService
{
    private readonly IClientAccessor _clientAccessor;
    private readonly ILogger<ClientService> _logger;

    public ClientService(IClientAccessor clientAccessor,
        ILogger<ClientService> logger)
    {
        _clientAccessor = clientAccessor;
        _logger = logger;
    }

    public async Task<Client> GetClient(string clientId)
    {
        var client = await _clientAccessor.GetClient(clientId);

        return client;
    }

    public async Task<Client?> FindClientByPostLogoutRedirectUriAsync(string postLogoutRedirectUri)
    {
        if (string.IsNullOrEmpty(postLogoutRedirectUri))
        {
            return null;
        }

        return await _clientAccessor.FindClientByPostLogoutRedirectUriAsync(postLogoutRedirectUri);
    }

    public async Task<Client> GetClient(ClientIdentity clientIdentity)
    {
        // Validate client secret if needed
        var client = await _clientAccessor.GetClient(clientIdentity.ClientId);

        switch (client.ClientType)
        {
            case ClientType.Confidential:
                if (string.IsNullOrEmpty(clientIdentity.Secret))
                {
                    _logger.LogWarning("Secret is required for client {ClientId}", clientIdentity.ClientId);

                    throw new SecurityException($"Secret is required for client {clientIdentity.ClientId}");
                }

                var matchedSecret = client.Secrets.FirstOrDefault(s => HashHelper.VerifyClientSecret(clientIdentity.Secret, s));

                if (matchedSecret == null)
                {
                    _logger.LogWarning("No valid secret provided for client {ClientId}", clientIdentity.ClientId);

                    throw new SecurityException($"No valid secret provided for client {clientIdentity.ClientId}");
                }

                // SEC-013: re-hash legacy (unsalted) stored secrets with the salted
                // KDF on successful verification — the plaintext is only available here.
                if (HashHelper.IsLegacyClientSecret(matchedSecret) && _clientAccessor is IClientSecretRehasher rehasher)
                {
                    try
                    {
                        await rehasher.RehashClientSecretAsync(client.ClientId, matchedSecret, HashHelper.HashClientSecret(clientIdentity.Secret));
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to re-hash legacy client secret for client {ClientId}", client.ClientId);
                    }
                }

                return client;
            case ClientType.Public:
                return client;
        }

        _logger.LogWarning("Client {ClientId} not found", clientIdentity.ClientId);

        throw new Exception($"Client '{clientIdentity.ClientId}' not found");
    }
}
