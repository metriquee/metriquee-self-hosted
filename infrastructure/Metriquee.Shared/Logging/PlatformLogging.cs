using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Metriquee.Shared.Logging;

/// <summary>
///     How the platform services write their own logs. <c>LOG_FORMAT</c> picks the console format: <c>text</c>
///     (default, the .NET simple console) or <c>json</c> (the .NET JSON console formatter, one object per line,
///     for log shippers such as Loki, Fluent Bit or Vector). Any other value stops the service at start.
///     The same entries also go to Mongo <c>system_logs</c> for the dashboard's System logs page (see
///     <see cref="SystemLogProvider" />). Needs the app registry (<c>AddAppRegistry</c>), whose database it uses.
/// </summary>
public static class PlatformLogging
{
    public const string FormatKey = "LOG_FORMAT";

    /// <param name="service">ingest-api, query-api or worker-service: the service column of System logs.</param>
    public static IHostApplicationBuilder AddPlatformLogging(this IHostApplicationBuilder builder, string service)
    {
        builder.Services.AddSingleton(new PlatformService(service));
        builder.Services.AddSingleton<SystemLogQueue>();
        builder.Services.AddSingleton<ILoggerProvider, SystemLogProvider>();
        builder.Services.AddHostedService<SystemLogWriter>();

        var format = builder.Configuration[FormatKey]?.Trim().ToLowerInvariant();
        switch (format)
        {
            case null or "" or "text":
                break;
            case "json":
                builder.Logging.AddJsonConsole(options =>
                {
                    options.UseUtcTimestamp = true;
                    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
                    options.IncludeScopes = true;
                });
                break;
            default:
                throw new InvalidOperationException($"{FormatKey} must be 'text' or 'json', not '{format}'.");
        }

        return builder;
    }
}
