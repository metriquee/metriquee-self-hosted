using Metriquee.QueryApi.Configuration;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Storage;

public static class MongoModule
{
    public static IServiceCollection AddMongo(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(MongoSettings.SectionName);
        var settings = section.Get<MongoSettings>()!;
        services.Configure<MongoSettings>(section);

        RegisterSerializers();

        services.AddSingleton<IMongoClient>(new MongoClient(settings.ConnectionString));
        services.AddSingleton(sp => sp.GetRequiredService<IMongoClient>().GetDatabase(settings.Database));
        services.AddSingleton<MongoCollections>();
        services.AddHostedService<MongoIndexInitializer>();

        return services;
    }

    /// <summary>
    ///     Stores <see cref="DateTimeOffset" /> as a native BSON UTC date so time-range filters and
    ///     <c>$dateTrunc</c> bucketing work. Read and write serializers must agree — the worker registers
    ///     the same representation (see Metriquee.WorkerService). <c>TryRegister</c> is idempotent.
    /// </summary>
    private static void RegisterSerializers()
    {
        BsonSerializer.TryRegisterSerializer(new DateTimeOffsetSerializer(BsonType.DateTime));
    }
}