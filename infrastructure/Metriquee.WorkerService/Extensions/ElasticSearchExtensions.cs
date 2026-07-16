using Elastic.Clients.Elasticsearch;
using Elastic.Transport;
using Metriquee.WorkerService.Configuration;

namespace Metriquee.WorkerService.Extensions;

public static class ElasticSearchExtensions
{
    public static IServiceCollection AddElasticSearch(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(ElasticSearchSettings.SectionName);
        var settings = section.Get<ElasticSearchSettings>()!;

        services.Configure<ElasticSearchSettings>(section);

        services.AddSingleton<ElasticsearchClient>(_ =>
        {
            var authentication = new BasicAuthentication(settings.Username, settings.Password);
            var clientSettings = new ElasticsearchClientSettings(new Uri(settings.Url)).Authentication(authentication);
            return new ElasticsearchClient(clientSettings);
        });

        return services;
    }
}