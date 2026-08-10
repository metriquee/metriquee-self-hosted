using Metriquee.WorkerService.Configuration;
using Microsoft.Extensions.Options;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;

namespace Metriquee.WorkerService.Extensions;

public static class MongoExtensions
{
    public static IServiceCollection AddMongo(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<MongoSettings>(configuration.GetSection(MongoSettings.SectionName));

        // Store DateTimeOffset as a native BSON UTC date so the query API can do time-range filters
        // and $dateTrunc bucketing. Read/write serializers must agree — Metriquee.QueryApi registers
        // the same representation. TryRegister is idempotent.
        BsonSerializer.TryRegisterSerializer(new DateTimeOffsetSerializer(BsonType.DateTime));

        // Bind through IOptions inside the factories rather than reading the section here: registration
        // runs before the host is built, so configuration sources added afterwards would otherwise be
        // ignored and the client would keep the appsettings.json connection string.
        services.AddSingleton<IMongoClient>(sp =>
            new MongoClient(sp.GetRequiredService<IOptions<MongoSettings>>().Value.ConnectionString));
        services.AddSingleton(sp => sp.GetRequiredService<IMongoClient>()
            .GetDatabase(sp.GetRequiredService<IOptions<MongoSettings>>().Value.Database));

        return services;
    }
}