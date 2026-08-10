using Metriquee.QueryApi.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;

namespace Metriquee.QueryApi.Storage;

public static class MongoModule
{
    public static IServiceCollection AddMongo(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MongoSettings>(configuration.GetSection(MongoSettings.SectionName));

        RegisterSerializers();

        // Bind through IOptions inside the factories rather than reading the section here: registration
        // runs before builder.Build(), so any configuration source added afterwards (notably a test host's
        // ConfigureAppConfiguration) would otherwise be ignored and the client would keep the
        // appsettings.json connection string.
        services.AddSingleton<IMongoClient>(sp =>
            new MongoClient(sp.GetRequiredService<IOptions<MongoSettings>>().Value.ConnectionString));
        services.AddSingleton(sp => sp.GetRequiredService<IMongoClient>()
            .GetDatabase(sp.GetRequiredService<IOptions<MongoSettings>>().Value.Database));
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