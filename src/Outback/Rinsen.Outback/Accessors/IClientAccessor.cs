using System.Threading.Tasks;
using Rinsen.Outback.Clients;

namespace Rinsen.Outback.Accessors;

public interface IClientAccessor
{
    Task<Client> GetClient(string clientId);

    /// <summary>
    /// Finds the active client that has registered the given post-logout redirect
    /// URI, or <c>null</c> when no client has registered it.
    /// </summary>
    Task<Client?> FindClientByPostLogoutRedirectUriAsync(string postLogoutRedirectUri);
}
