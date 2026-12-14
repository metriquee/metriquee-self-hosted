using Elastic.Clients.Elasticsearch;
using Elastic.Transport;
using Metriquee.WorkerService.Configuration;
using Metriquee.WorkerService.Search;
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

        // Plain HTTP for the few calls with no typed client in use here (delete_by_query, ILM, templates).
        // Deleting by query can take minutes on a large stream.
        services.AddHttpClient(SearchMaintenance.HttpClientName, (sp, http) =>
        {
            var settings = sp.GetRequiredService<IOptions<ElasticSearchSettings>>().Value;
            http.BaseAddress = new Uri(settings.Url.TrimEnd('/') + "/");
            http.Timeout = TimeSpan.FromMinutes(30);
            http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"{settings.Username}:{settings.Password}")));
        });

        return services;
    }
}