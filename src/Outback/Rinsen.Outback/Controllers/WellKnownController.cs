using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Primitives;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Configuration;
using Rinsen.Outback.Models;
using Rinsen.Outback.WellKnown;
using System.Linq;
using System.Threading.Tasks;

namespace Rinsen.Outback.Controllers;

[ApiController]
[AllowAnonymous]
[Route(".well-known")]
public class WellKnownController : ControllerBase
{
    private readonly IWellKnownSigningAccessor _wellKnownSigningAccessor;
    private readonly IAllowedCorsOriginsAccessor _allowedCorsOriginsAccessor;
    private readonly IScopeAccessor _wellKnownScopeAccessor;
    private readonly IOutbackConfigurationAccessor _outbackConfigurationAccessor;
    private readonly ILogger<WellKnownController> _logger;

    public WellKnownController(IWellKnownSigningAccessor wellKnownSigningAccessor,
        IAllowedCorsOriginsAccessor allowedCorsOriginsAccessor,
        IScopeAccessor wellKnownScopeAccessor,
        IOutbackConfigurationAccessor outbackConfigurationAccessor,
        ILogger<WellKnownController> logger)
    {
        _wellKnownSigningAccessor = wellKnownSigningAccessor;
        _allowedCorsOriginsAccessor = allowedCorsOriginsAccessor;
        _wellKnownScopeAccessor = wellKnownScopeAccessor;
        _outbackConfigurationAccessor = outbackConfigurationAccessor;
        _logger = logger;
    }

    [HttpGet]
    [Route("openid-configuration")]
    public async Task<OpenIdConfiguration> OpenIdConfiguration()
    {
        await AddCorsHeadersIfRequiredAndSupported();

        var baseUrl = HttpContext.Request.Scheme + "://" + HttpContext.Request.Host.ToString();
        var scopes = await _wellKnownScopeAccessor.GetScopesAsync();

        var openIdConfiguration = new OpenIdConfiguration
        {
            Issuer = baseUrl,
            JwksUri = $"{baseUrl}/.well-known/openid-configuration/jwks",
            AuthorizationEndpoint = $"{baseUrl}/oauth/authorize",
            // STD-001: the Pushed Authorization Request endpoint (RFC 9126). PAR
            // is always available; the server does not globally require it
            // (per-client enforcement is a separate, per-client setting).
            PushedAuthorizationRequestEndpoint = $"{baseUrl}/oauth/par",
            RequirePushedAuthorizationRequests = false,
            TokenEndpoint = $"{baseUrl}/oauth/token",
            // OIDC-010: the token revocation endpoint (RFC 7009).
            RevocationEndpoint = $"{baseUrl}/oauth/revoke",
            UserInfoEndpoint = $"{baseUrl}/oauth/userinfo",
            EndSessionEndpoint = $"{baseUrl}/oauth/logout",
            FrontchannelLogoutSupported = true,
            // OIDC-011: back-channel logout (OIDC Back-Channel Logout 1.0). The
            // OpenID Provider sends a signed logout_token to each client's
            // backchannel_logout_uri when a session ends; backchannel_logout_session_supported
            // is true because the logout_token carries the sid claim.
            BackchannelLogoutSupported = true,
            BackchannelLogoutSessionSupported = true,
            CodeChallengeMethodsSupported = ["S256"],
            PromptValuesSupported = ["none", "login", "consent", "select_account"],
            ResponseTypesSupported = ["code"],
            IdTokenSigningAlgValuesSupported = ["ES256"],
            SubjectTypesSupported = ["public"],
            ScopesSupported = scopes.Where(m => m.ShowInDiscoveryDocument).Select(m => m.ScopeName).ToList()
        };

        if (await _outbackConfigurationAccessor.IsClientSecretBasicAuthenticationActiveAsync())
        {
            openIdConfiguration.TokenEndpointAuthMethodsSupported.Add("client_secret_basic");
            openIdConfiguration.RevocationEndpointAuthMethodsSupported.Add("client_secret_basic");
        }

        if (await _outbackConfigurationAccessor.IsClientSecretPostAuthenticationActiveAsync())
        {
            openIdConfiguration.TokenEndpointAuthMethodsSupported.Add("client_secret_post");
            openIdConfiguration.RevocationEndpointAuthMethodsSupported.Add("client_secret_post");
        }

        if (await _outbackConfigurationAccessor.IsCodeGrantActiveAsync())
        {
            openIdConfiguration.GrantTypesSupported.Add("authorization_code");
        }

        if (await _outbackConfigurationAccessor.IsDeviceAuthorizationGrantActiveAsync())
        {
            openIdConfiguration.DeviceAuthorizationEndpoint = $"{baseUrl}/oauth/device_authorization";
            openIdConfiguration.GrantTypesSupported.Add("urn:ietf:params:oauth:grant-type:device_code");
        }

        if (await _outbackConfigurationAccessor.IsClientCredentialsGrantActiveAsync())
        {
            openIdConfiguration.GrantTypesSupported.Add("client_credentials");
        }

        if (await _outbackConfigurationAccessor.IsRefreshTokenGrantActiveAsync())
        {
            openIdConfiguration.GrantTypesSupported.Add("refresh_token");
        }

        return openIdConfiguration;
    }

    private async Task AddCorsHeadersIfRequiredAndSupported()
    {
        if (Request.Headers.TryGetValue("Origin", out var origin))
        {
            if (StringValues.IsNullOrEmpty(origin))
            {
                _logger.LogInformation("No content of Origin header found");
            }
            else
            {
                var origins = await _allowedCorsOriginsAccessor.GetOrigins();

                if (origins.Contains(origin.ToString()))
                {
                    Response.Headers.AccessControlAllowOrigin = origin;
                }
                else
                {
                    _logger.LogInformation("No valid origin found for {origin}", origin.ToString());
                }
            }
        }
    }

    [HttpGet]
    [Route("openid-configuration/jwks")]
    public async Task<EllipticCurveJsonWebKeyModelKeys> OpenIdConfigurationJwks()
    {
        await AddCorsHeadersIfRequiredAndSupported();

        var keyModel = await _wellKnownSigningAccessor.GetEllipticCurveJsonWebKeyModelKeys();

        return keyModel;
    }
}
