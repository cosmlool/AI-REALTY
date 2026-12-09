using AIRealty.Application.Abstractions;
using AIRealty.Application.Services;
using AIRealty.Integrations.Sources;
using Microsoft.Extensions.DependencyInjection;

namespace AIRealty.Integrations;

public static class DependencyInjection
{
    public static IServiceCollection AddIntegrations(this IServiceCollection services)
    {
        services.AddHttpClient<GisTorgiPublicFeedAdapter>(client =>
            client.Timeout = TimeSpan.FromSeconds(45));
        services.AddHttpClient("OpenStreetMapPbfDownloader", client =>
            client.Timeout = Timeout.InfiniteTimeSpan);
        services.AddSingleton(provider => new OpenStreetMapPbfDownloader(
            provider.GetRequiredService<IHttpClientFactory>().CreateClient("OpenStreetMapPbfDownloader")));
        services.AddSingleton<OpenStreetMapPbfFeatureScanner>();
        services.AddSingleton<OpenStreetMapFeatureSnapshotStore>();
        services.AddSingleton<OpenStreetMapPropertyDiscoveryAdapter>();
        services.AddSingleton<ISourceAdapterDescriptor>(provider =>
            provider.GetRequiredService<GisTorgiPublicFeedAdapter>());
        services.AddSingleton<ISourceAdapterDescriptor>(provider =>
            provider.GetRequiredService<OpenStreetMapPropertyDiscoveryAdapter>());
        services.AddSingleton<ISourceAdapterCatalog, SourceAdapterCatalog>();
        services.AddScoped<IListingCollectionService, ListingCollectionService>();
        services.AddScoped<IPropertyDiscoveryService, PropertyDiscoveryService>();
        services.AddScoped<IOwnerDiscoveryService, OwnerDiscoveryService>();
        return services;
    }
}
