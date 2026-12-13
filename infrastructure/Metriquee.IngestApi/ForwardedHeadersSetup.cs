using Metriquee.Shared.Hosting;
using Microsoft.AspNetCore.HttpOverrides;

namespace Metriquee.IngestApi;

/// <summary>Honours X-Forwarded-* only from trusted proxies (see <see cref="TrustedProxies" />).</summary>
internal static class ForwardedHeadersSetup
{
    public static IServiceCollection AddTrustedForwardedHeaders(this IServiceCollection services,
        IConfiguration configuration)
    {
        var networks = TrustedProxies.ForThisHost(configuration[TrustedProxies.ConfigKey]);
        return services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto |
                                       ForwardedHeaders.XForwardedHost;
            // Walk a chain of proxies (edge proxy -> bundled nginx -> service) while each hop is trusted.
            options.ForwardLimit = null;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            foreach (var network in networks) options.KnownIPNetworks.Add(network);
        });
    }
}
