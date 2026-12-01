using System.Collections.Generic;
using Rinsen.Outback.Clients;

namespace Rinsen.Outback.Models;

/// <summary>
/// The model for the consent screen. It carries the original authorization request
/// parameters (so the code grant and the redirect back to the client can be completed
/// after the user decides), the scopes being requested (for display), and the user's
/// decision.
/// </summary>
public class ConsentModel
{
    /// <summary>The client identifier from the authorization request.</summary>
    public string ClientId { get; set; } = string.Empty;

    /// <summary>The redirect URI the client will be sent back to.</summary>
    public string RedirectUri { get; set; } = string.Empty;

    /// <summary>The space-delimited scope being requested.</summary>
    public string Scope { get; set; } = string.Empty;

    /// <summary>The opaque state value, echoed back to the client unchanged.</summary>
    public string State { get; set; } = string.Empty;

    /// <summary>The PKCE code challenge.</summary>
    public string CodeChallenge { get; set; } = string.Empty;

    /// <summary>The PKCE code challenge method (S256).</summary>
    public string CodeChallengeMethod { get; set; } = string.Empty;

    /// <summary>The response type (code).</summary>
    public string ResponseType { get; set; } = string.Empty;

    /// <summary>The response mode (empty for query, form_post for the form_post mode).</summary>
    public string ResponseMode { get; set; } = string.Empty;

    /// <summary>The OIDC nonce, carried through to the ID token.</summary>
    public string Nonce { get; set; } = string.Empty;

    /// <summary>The scopes being requested, for display on the consent screen.</summary>
    public List<ClientScope> Scopes { get; set; } = new List<ClientScope>();

    /// <summary>True when the user authorizes the request, false when the user denies it.</summary>
    public bool Authorize { get; set; }

    /// <summary>
    /// Rebuilds the <see cref="AuthorizeModel"/> for the original authorization request
    /// from the parameters captured on the consent screen.
    /// </summary>
    public AuthorizeModel ToAuthorizeModel() => new()
    {
        ClientId = ClientId,
        CodeChallenge = CodeChallenge,
        CodeChallengeMethod = CodeChallengeMethod,
        Nonce = Nonce,
        RedirectUri = RedirectUri,
        ResponseType = ResponseType,
        ResponseMode = ResponseMode,
        Scope = Scope,
        State = State,
    };
}
