using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Helpers;

namespace SampleServer.InMemoryAccessors
{
    public class ClientAccessor : IClientAccessor
    {
        private static readonly string[] KnownClientIds =
        {
            "MachineToMachineClientId",
            "PKCEWebClientId",
            "DeviceAuthorizationClientId",
            "ParRequiredClientId"
        };

        public Task<Client> GetClient(string clientId)
        {
            switch (clientId)
            {
                case "MachineToMachineClientId":
                    return Task.FromResult(new Client
                    {
                        AccessTokenLifetime = 100,
                        ClientClaims = new List<ClientClaim> { new ClientClaim { Type = "extra_claim", Value = "with value" } },
                        ClientId = clientId,
                        ClientType = ClientType.Confidential,
                        ConsentRequired = false,
                        IdentityTokenLifetime = 300,
                        IssueRefreshToken = false,
                        Secrets = new List<string>
                        {
                            HashHelper.HashClientSecret("pwd")
                        },
                        Scopes = new List<string>
                        {
                            "messaging"
                        },
                        SupportedGrantTypes = new List<string>
                        {
                            "client_credentials"
                        }
                    });
                case "PKCEWebClientId":
                    return Task.FromResult(new Client
                    {
                        AccessTokenLifetime = 100,
                        ClientId = clientId,
                        ClientType = ClientType.Confidential,
                        ConsentRequired = false,
                        IdentityTokenLifetime = 300,
                        IssueIdentityToken = true,
                        IssueRefreshToken = false,
                        LoginRedirectUris = new List<string> { "https://my.domain/signin-oidc" },
                        PostLogoutRedirectUris = new List<string> { "https://my.domain/signout" },
                        Secrets = new List<string>
                        {
                            HashHelper.HashClientSecret("pwd")
                        },
                        Scopes = new List<string>
                        {
                            "openid",
                            "profile",
                            "messaging"
                        },
                        SupportedGrantTypes = new List<string>
                        {
                            "authorization_code"
                        }
                    });
                case "ParRequiredClientId":
                    // STD-001: a confidential client that requires Pushed
                    // Authorization Requests (RFC 9126) — the authorize endpoint
                    // rejects direct authorization requests and only accepts a
                    // request_uri obtained from the PAR endpoint.
                    return Task.FromResult(new Client
                    {
                        AccessTokenLifetime = 100,
                        ClientId = clientId,
                        ClientType = ClientType.Confidential,
                        ConsentRequired = false,
                        IdentityTokenLifetime = 300,
                        IssueIdentityToken = true,
                        IssueRefreshToken = false,
                        LoginRedirectUris = new List<string> { "https://my.domain/signin-oidc" },
                        PostLogoutRedirectUris = new List<string> { "https://my.domain/signout" },
                        RequirePushedAuthorizationRequests = true,
                        Secrets = new List<string>
                        {
                            HashHelper.HashClientSecret("pwd")
                        },
                        Scopes = new List<string>
                        {
                            "openid",
                            "profile",
                            "messaging"
                        },
                        SupportedGrantTypes = new List<string>
                        {
                            "authorization_code"
                        }
                    });
                case "DeviceAuthorizationClientId":
                    return Task.FromResult(new Client
                    {
                        AccessTokenLifetime = 100,
                        ClientId = clientId,
                        ClientType = ClientType.Public,
                        ConsentRequired = false,
                        IdentityTokenLifetime = 300,
                        IssueIdentityToken = true,
                        IssueRefreshToken = false,
                        LoginRedirectUris = new List<string>(),
                        Secrets = new List<string>(),
                        DeviceCodeUserCompletionLifetime = 100,
                        Scopes = new List<string>
                        {
                            "openid",
                            "profile"
                        },
                        SupportedGrantTypes = new List<string>
                        {
                            "urn:ietf:params:oauth:grant-type:device_code"
                        }
                    });
                default:
                    throw new Exception($"No client for client id '{clientId}' found");
            }
        }

        public Task<Client?> FindClientByPostLogoutRedirectUriAsync(string postLogoutRedirectUri)
        {
            foreach (var clientId in KnownClientIds)
            {
                var client = GetClient(clientId).Result;

                if (client.PostLogoutRedirectUris.Any(uri => string.Equals(uri, postLogoutRedirectUri)))
                {
                    return Task.FromResult<Client?>(client);
                }
            }

            return Task.FromResult<Client?>(null);
        }
    }
}
