using Metriquee.WorkerService.Configuration;
using Microsoft.Extensions.Options;
using Minio;
using Minio.DataModel.Args;

namespace Metriquee.WorkerService.Extensions;

public static class MinIoExtensions
{
    public static IServiceCollection AddMinIo(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MinIoSettings>(configuration.GetSection(MinIoSettings.SectionName));

        // Bind through IOptions inside the factory rather than reading the section here: registration runs
        // before the host is built, so configuration sources added afterwards would otherwise be ignored.
        services.AddSingleton<IMinioClient>(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<MinIoSettings>>().Value;
            return new MinioClient()
                .WithEndpoint(settings.Endpoint)
                .WithCredentials(settings.AccessKey, settings.SecretKey)
                .WithSSL(settings.Secure)
                .Build();
        });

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