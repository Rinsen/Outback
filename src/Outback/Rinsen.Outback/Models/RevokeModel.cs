using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;

namespace Rinsen.Outback.Models;

/// <summary>
/// OIDC-010: binds the parameters of the token revocation endpoint (RFC 7009).
/// </summary>
public class RevokeModel
{
    /// <summary>
    /// Binds from token
    /// </summary>
    [Required]
    [BindProperty(Name = "token")]
    public string Token { get; set; } = string.Empty;

    /// <summary>
    /// Binds from token_type_hint. OPTIONAL. A hint indicating the type of the
    /// token submitted for revocation: <c>access_token</c> or <c>refresh_token</c>.
    /// </summary>
    [BindProperty(Name = "token_type_hint")]
    public string TokenTypeHint { get; set; } = string.Empty;

    /// <summary>
    /// Binds from client_id
    /// </summary>
    [BindProperty(Name = "client_id")]
    public string ClientId { get; set; } = string.Empty;

    /// <summary>
    /// Binds from client_secret
    /// </summary>
    [BindProperty(Name = "client_secret")]
    public string ClientSecret { get; set; } = string.Empty;
}
