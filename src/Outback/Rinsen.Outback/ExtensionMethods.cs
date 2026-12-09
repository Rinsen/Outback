using System;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Rinsen.Outback;
using Rinsen.Outback.Accessors;
using Rinsen.Outback.Clients;
using Rinsen.Outback.Configuration;
using Rinsen.Outback.Grants;
using Rinsen.Outback.Helpers;
using Rinsen.Outback.JwtTokens;

namespace Microsoft.Extensions.DependencyInjection;

public static class ExtensionMethods
{
    public static void AddRinsenOutback(this IServiceCollection services)
    {
        var outbackOptions = new OutbackOptions();

        services.AddSingleton(outbackOptions);
        AddServices(services);

        if (outbackOptions.UseDefaultConfigurationAccessor)
        {
            services.AddSingleton<IOutbackConfigurationAccessor, DefaultOutbackConfigurationAccessor>();
        }
    }

    public static void AddRinsenOutback(this IServiceCollection services, Action<OutbackOptions> outbackOptionsAction)
    {
        var outbackOptions = new OutbackOptions();

        outbackOptionsAction.Invoke(outbackOptions);

        services.AddSingleton(outbackOptions);
        AddServices(services);

        if (outbackOptions.UseDefaultConfigurationAccessor)
        {
            services.AddSingleton<IOutbackConfigurationAccessor, DefaultOutbackConfigurationAccessor>();
        }
    }

    private static void AddServices(IServiceCollection services)
    {
        services.AddSingleton<RandomStringGenerator>();
        services.AddScoped<IClientService, ClientService>();
        services.AddScoped<ITokenService, TokenService>();

        // OIDC-011: default back-channel logout notifier. A host that uses the
        // identity provider (AddRinsenIdentity) registers a concrete
        // implementation before this runs, so TryAdd keeps that one; hosts that
        // only use the protocol library get a no-op so the controllers still
        // resolve.
        services.TryAddScoped<IBackchannelLogoutNotifier, NoOpBackchannelLogoutNotifier>();

        // STD-001: default Pushed Authorization Request store (RFC 9126). A host
        // that uses the identity provider (AddRinsenIdentity) registers a
        // persistent (EF) implementation before this runs, so TryAdd keeps that
        // one; hosts that only use the protocol library (e.g. the SampleServer)
        // get an in-memory singleton so the PAR endpoint resolves out of the box.
        services.TryAddSingleton<IPushedAuthorizationRequestStore, InMemoryPushedAuthorizationRequestStore>();

        services.AddScoped<IRefreshTokenGrantTypeHandler, RefreshTokenGrantTypeHandler>();

        // Register every grant type handler so OAuthController's
        // IEnumerable<IGrantTypeHandler> resolves to all of them and each
        // grant type maps to its handler at runtime.
        services.AddScoped<IGrantTypeHandler, AuthorizationCodeGrantTypeHandler>();
        services.AddScoped<IGrantTypeHandler, RefreshTokenGrantTypeHandler>();
        services.AddScoped<IGrantTypeHandler, ClientCredentialsGrantTypeHandler>();
        services.AddScoped<IGrantTypeHandler, DeviceCodeGrantTypeHandler>();
    }

    public static IMvcBuilder AddRinsenOutbackControllers(this IMvcBuilder mvcBuilder)
    {
        mvcBuilder.AddApplicationPart(typeof(Client).Assembly);

        return mvcBuilder;
    }
}
