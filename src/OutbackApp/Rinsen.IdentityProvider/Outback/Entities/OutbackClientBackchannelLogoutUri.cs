using System;
using System.Text.Json.Serialization;

namespace Rinsen.IdentityProvider.Outback.Entities;

/// <summary>
/// OIDC-011: a back-channel logout URI registered for a client (OIDC
/// Back-Channel Logout 1.0). When the End-User's session ends, the OpenID
/// Provider POSTs a signed <c>logout_token</c> to this URI so the Relying
/// Party can tear down its own session.
/// </summary>
public class OutbackClientBackchannelLogoutUri : ICreatedAndUpdatedTimestamp, ISoftDelete
{
    public int Id { get; set; }

    public int ClientId { get; set; }

    public string BackchannelLogoutUri { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public DateTimeOffset Created { get; set; }

    public DateTimeOffset Updated { get; set; }

    public DateTimeOffset? Deleted { get; set; }

    [JsonIgnore]
    public virtual OutbackClient? Client { get; set; }
}
