using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace Rinsen.Outback.Models;

/// <summary>
/// STD-001: binds the parameters of the Pushed Authorization Request endpoint
/// (RFC 9126 §2.1). The client POSTs the authorization-request parameters it
/// would otherwise send in the query string of the authorize endpoint, together
/// with its client authentication (client_id / client_secret or a basic-auth
/// header). The Authorization Server stores the parameters under a unique,
/// single-use <c>request_uri</c> with a short lifetime.
/// </summary>
public class PushedAuthorizationRequestModel
{
    /// <summary>Binds from client_id (required for client authentication).</summary>
    [BindProperty(Name = "client_id")]
    public string ClientId { get; set; } = string.Empty;

    /// <summary>Binds from client_secret (client_secret_post authentication).</summary>
    [BindProperty(Name = "client_secret")]
    public string ClientSecret { get; set; } = string.Empty;

    /// <summary>Binds from response_type.</summary>
    [BindProperty(Name = "response_type")]
    public string ResponseType { get; set; } = string.Empty;

    /// <summary>Binds from scope.</summary>
    [BindProperty(Name = "scope")]
    public string Scope { get; set; } = string.Empty;

    /// <summary>Binds from redirect_uri.</summary>
    [BindProperty(Name = "redirect_uri")]
    public string RedirectUri { get; set; } = string.Empty;

    /// <summary>Binds from state.</summary>
    [BindProperty(Name = "state")]
    public string State { get; set; } = string.Empty;

    /// <summary>Binds from code_challenge (PKCE).</summary>
    [BindProperty(Name = "code_challenge")]
    public string CodeChallenge { get; set; } = string.Empty;

    /// <summary>Binds from code_challenge_method (PKCE).</summary>
    [BindProperty(Name = "code_challenge_method")]
    public string CodeChallengeMethod { get; set; } = string.Empty;

    /// <summary>Binds from nonce.</summary>
    [BindProperty(Name = "nonce")]
    public string Nonce { get; set; } = string.Empty;

    /// <summary>Binds from prompt.</summary>
    [BindProperty(Name = "prompt")]
    public string Prompt { get; set; } = string.Empty;

    /// <summary>Binds from max_age.</summary>
    [BindProperty(Name = "max_age")]
    public int? MaxAge { get; set; }

    /// <summary>Binds from acr_values.</summary>
    [BindProperty(Name = "acr_values")]
    public string AcrValues { get; set; } = string.Empty;

    /// <summary>Binds from claims.</summary>
    [BindProperty(Name = "claims")]
    public string Claims { get; set; } = string.Empty;

    /// <summary>Binds from response_mode.</summary>
    [BindProperty(Name = "response_mode")]
    public string ResponseMode { get; set; } = string.Empty;

    /// <summary>
    /// Converts the pushed parameters into the <see cref="AuthorizeModel"/> the
    /// authorize endpoint would otherwise bind from the query string.
    /// </summary>
    public AuthorizeModel ToAuthorizeModel()
    {
        return new AuthorizeModel
        {
            ClientId = ClientId,
            ResponseType = ResponseType,
            Scope = Scope,
            RedirectUri = RedirectUri,
            State = State,
            CodeChallenge = CodeChallenge,
            CodeChallengeMethod = CodeChallengeMethod,
            Nonce = Nonce,
            Prompt = Prompt,
            MaxAge = MaxAge,
            AcrValues = AcrValues,
            Claims = Claims,
            ResponseMode = ResponseMode,
        };
    }
}
