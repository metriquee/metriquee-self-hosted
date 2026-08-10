using Elastic.Clients.Elasticsearch;
using Elastic.Transport;
using Metriquee.WorkerService.Configuration;
using Microsoft.Extensions.Options;

namespace Metriquee.WorkerService.Extensions;

public static class ElasticSearchExtensions
{
    public static IServiceCollection AddElasticSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ElasticSearchSettings>(configuration.GetSection(ElasticSearchSettings.SectionName));

        // Bind through IOptions inside the factory rather than reading the section here: registration runs
        // before the host is built, so configuration sources added afterwards would otherwise be ignored.
        services.AddSingleton<ElasticsearchClient>(sp =>
        {
            var settings = sp.GetRequiredService<IOptions<ElasticSearchSettings>>().Value;
            var authentication = new BasicAuthentication(settings.Username, settings.Password);
            var clientSettings = new ElasticsearchClientSettings(new Uri(settings.Url)).Authentication(authentication);
            return new ElasticsearchClient(clientSettings);
        });

        return services;
    }
}