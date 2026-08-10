using Elastic.Clients.Elasticsearch;
using Elastic.Transport;
using Metriquee.QueryApi.Configuration;
using Microsoft.Extensions.Options;

namespace Metriquee.QueryApi.Storage;

/// <summary>
///     Registers the read-only Elasticsearch client used by <see cref="Reads.SearchReads" /> to query the
///     <c>log-events</c> index the worker populates. Mirrors the worker's client setup so both sides agree
///     on the same cluster/credentials. The client is lazy — registration never fails if ES is down; only
///     actual search calls do (mapped to 503 by the storage-error middleware).
/// </summary>
public static class ElasticSearchModule
{
    public static IServiceCollection AddElasticSearch(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ElasticSearchSettings>(configuration.GetSection(ElasticSearchSettings.SectionName));

        // Bind through IOptions inside the factory rather than reading the section here: registration runs
        // before builder.Build(), so configuration sources added afterwards would otherwise be ignored.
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
