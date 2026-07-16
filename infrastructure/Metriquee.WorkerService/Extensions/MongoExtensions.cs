using Metriquee.WorkerService.Configuration;
using MongoDB.Bson;
using MongoDB.Bson.Serialization;
using MongoDB.Bson.Serialization.Serializers;
using MongoDB.Driver;

namespace Metriquee.WorkerService.Extensions;

public static class MongoExtensions
{
    public static IServiceCollection AddMongo(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(MongoSettings.SectionName);
        var settings = section.Get<MongoSettings>()!;

        services.Configure<MongoSettings>(section);

        // Store DateTimeOffset as a native BSON UTC date so the query API can do time-range filters
        // and $dateTrunc bucketing. Read/write serializers must agree — Metriquee.QueryApi registers
        // the same representation. TryRegister is idempotent.
        BsonSerializer.TryRegisterSerializer(new DateTimeOffsetSerializer(BsonType.DateTime));

        services.AddSingleton<IMongoClient>(new MongoClient(settings.ConnectionString));
        services.AddSingleton(sp => sp.GetRequiredService<IMongoClient>().GetDatabase(settings.Database));

        return services;
    }
}