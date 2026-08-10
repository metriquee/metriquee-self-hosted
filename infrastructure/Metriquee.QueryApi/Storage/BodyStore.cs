using System.Text;
using Metriquee.QueryApi.Configuration;
using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;

namespace Metriquee.QueryApi.Storage;

public sealed class BodyFetchResult
{
    public static readonly BodyFetchResult None = new();

    public static readonly BodyFetchResult Failed = new() { Unavailable = true };
    public string? Content { get; init; }
    public bool Unavailable { get; init; }

    public static BodyFetchResult Ok(string content)
    {
        return new BodyFetchResult { Content = content };
    }
}

/// <summary>Reads request/response bodies that the worker stored in MinIO under per-event keys.</summary>
public sealed class BodyStore(IMinioClient minio, IOptions<MinIoSettings> settings, ILogger<BodyStore> logger)
{
    private readonly string _bucket = settings.Value.Bucket;

    public async Task<BodyFetchResult> FetchAsync(string? objectKey, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(objectKey)) return BodyFetchResult.None;

        try
        {
            using var buffer = new MemoryStream();
            await minio.GetObjectAsync(new GetObjectArgs()
                .WithBucket(_bucket)
                .WithObject(objectKey)
                .WithCallbackStream(stream => stream.CopyTo(buffer)), ct);

            return BodyFetchResult.Ok(Encoding.UTF8.GetString(buffer.ToArray()));
        }
        catch (Exception ex)
        {
            // A missing/unreadable body must not break the detail view — surface it as unavailable.
            logger.LogWarning(ex, "Failed to fetch body {ObjectKey} from MinIO", objectKey);
            return BodyFetchResult.Failed;
        }
    }
}

public static class MinioModule
{
    public static IServiceCollection AddMinio(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MinIoSettings>(configuration.GetSection(MinIoSettings.SectionName));

        // Bind through IOptions inside the factory rather than reading the section here: registration runs
        // before builder.Build(), so configuration sources added afterwards would otherwise be ignored.
        services.AddSingleton<IMinioClient>(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<MinIoSettings>>().Value;
            return new MinioClient()
                .WithEndpoint(settings.Endpoint)
                .WithCredentials(settings.AccessKey, settings.SecretKey)
                .WithSSL(settings.Secure)
                .Build();
        });

        services.AddSingleton<BodyStore>();
        return services;
    }
}