using Metriquee.WorkerService.Configuration;
using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;

namespace Metriquee.WorkerService.Extensions;

public static class MinIoExtensions
{
    public static IServiceCollection AddMinIo(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(MinIoSettings.SectionName);
        var settings = section.Get<MinIoSettings>()!;

        services.Configure<MinIoSettings>(section);

        services.AddSingleton<IMinioClient>(_ =>
            new MinioClient()
                .WithEndpoint(settings.Endpoint)
                .WithCredentials(settings.AccessKey, settings.SecretKey)
                .WithSSL(settings.Secure)
                .Build());

        // Ensure the target bucket exists at startup so the worker doesn't depend on an
        // external init step (e.g. the minio-init compose container) having run.
        services.AddHostedService<MinIoBucketInitializer>();

        return services;
    }
}

internal sealed class MinIoBucketInitializer(
    IMinioClient minioClient,
    IOptions<MinIoSettings> settings,
    ILogger<MinIoBucketInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var bucket = settings.Value.Bucket;

        var exists = await minioClient.BucketExistsAsync(
            new BucketExistsArgs().WithBucket(bucket), cancellationToken);

        if (exists)
        {
            logger.LogInformation("MinIO bucket {Bucket} already exists", bucket);
            return;
        }

        await minioClient.MakeBucketAsync(new MakeBucketArgs().WithBucket(bucket), cancellationToken);
        logger.LogInformation("MinIO bucket {Bucket} created", bucket);
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
}