using System.Threading.Tasks;

namespace Rinsen.Outback.Clients;

public interface IClientService
{
    Task<Client> GetClient(string clientId);
    Task<Client> GetClient(ClientIdentity clientIdentity);

    /// <summary>
    /// Finds the active client that has registered the given post-logout redirect
    /// URI, or <c>null</c> when no client has registered it.
    /// </summary>
    Task<Client?> FindClientByPostLogoutRedirectUriAsync(string postLogoutRedirectUri);
}
