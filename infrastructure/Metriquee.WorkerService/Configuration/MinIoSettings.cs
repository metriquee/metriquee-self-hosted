namespace Metriquee.WorkerService.Configuration;

public sealed class MinIoSettings
{
    public const string SectionName = "MinIO";

    public required string Endpoint { get; init; }
    public required string AccessKey { get; init; }
    public required string SecretKey { get; init; }
    public required string Bucket { get; init; }
    public bool Secure { get; init; }
}