using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Rinsen.Outback.WellKnown;

public class OpenIdConfiguration
{
    [JsonPropertyName("issuer")]
    public string Issuer { get; set; } = string.Empty;

    [JsonPropertyName("jwks_uri")]
    public string JwksUri { get; set; } = string.Empty;

    [JsonPropertyName("authorization_endpoint")]
    public string AuthorizationEndpoint { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    [JsonPropertyName("device_authorization_endpoint")]
    public string DeviceAuthorizationEndpoint { get; set; } = string.Empty;

    [JsonPropertyName("token_endpoint")]
    public string TokenEndpoint { get; set; } = string.Empty;

    [JsonPropertyName("revocation_endpoint")]
    public string RevocationEndpoint { get; set; } = string.Empty;

    [JsonPropertyName("userinfo_endpoint")]
    public string UserInfoEndpoint { get; set; } = string.Empty;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    [JsonPropertyName("end_session_endpoint")]
    public string EndSessionEndpoint { get; set; } = string.Empty;

    [JsonPropertyName("frontchannel_logout_supported")]
    public bool FrontchannelLogoutSupported { get; set; }

    [JsonPropertyName("frontchannel_logout_session_supported")]
    public bool FrontchannelLogoutSessionSupported { get; set; }

    [JsonPropertyName("backchannel_logout_supported")]
    public bool BackchannelLogoutSupported { get; set; }

    [JsonPropertyName("backchannel_logout_session_supported")]
    public bool BackchannelLogoutSessionSupported { get; set; }

    [JsonPropertyName("scopes_supported")]
    public List<string> ScopesSupported { get; set; } = new List<string>();

    [JsonPropertyName("claims_supported")]
    public List<string> ClaimsSupported { get; set; } = new List<string>();

    [JsonPropertyName("grant_types_supported")]
    public List<string> GrantTypesSupported { get; set; } = new List<string>();

    [JsonPropertyName("response_types_supported")]
    public List<string> ResponseTypesSupported { get; set; } = new List<string>();

    [JsonPropertyName("id_token_signing_alg_values_supported")]
    public List<string> IdTokenSigningAlgValuesSupported { get; set; } = new List<string>();

    [JsonPropertyName("token_endpoint_auth_methods_supported")]
    public List<string> TokenEndpointAuthMethodsSupported { get; set; } = new List<string>();

    [JsonPropertyName("revocation_endpoint_auth_methods_supported")]
    public List<string> RevocationEndpointAuthMethodsSupported { get; set; } = new List<string>();

    [JsonPropertyName("subject_types_supported")]
    public List<string> SubjectTypesSupported { get; set; } = new List<string>();

    [JsonPropertyName("code_challenge_methods_supported")]
    public List<string> CodeChallengeMethodsSupported { get; set; } = new List<string>();

    [JsonPropertyName("prompt_values_supported")]
    public List<string> PromptValuesSupported { get; set; } = new List<string>();

    [JsonPropertyName("request_parameter_supported")]
    public bool RequestParameterSupported { get; set; }

    /// <summary>
    /// STD-001: the Pushed Authorization Request endpoint (RFC 9126 §2.1).
    /// Present when the Authorization Server supports PAR (it always does here).
    /// </summary>
    [JsonPropertyName("pushed_authorization_request_endpoint")]
    public string PushedAuthorizationRequestEndpoint { get; set; } = string.Empty;

    /// <summary>
    /// STD-001: a Boolean indicating whether the Authorization Server globally
    /// requires Pushed Authorization Requests (RFC 9126 §2.1). Per-client
    /// enforcement (a client's <c>require_pushed_authorization_requests</c>) is
    /// a separate, per-client setting applied at the authorize endpoint.
    /// </summary>
    [JsonPropertyName("require_pushed_authorization_requests")]
    public bool RequirePushedAuthorizationRequests { get; set; }
}
