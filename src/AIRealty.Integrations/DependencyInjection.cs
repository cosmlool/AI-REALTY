using AIRealty.Application.Abstractions;
using AIRealty.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AIRealty.Integrations;

public static class DependencyInjection
{
    public static IServiceCollection AddIntegrations(this IServiceCollection services)
    {
        // Concrete adapters are registered here as they are implemented. Each adapter
        // should be registered once as its concrete type and exposed as a descriptor.
        services.AddSingleton<ISourceAdapterCatalog, SourceAdapterCatalog>();
        services.AddScoped<IListingCollectionService, ListingCollectionService>();
        services.AddScoped<IPropertyDiscoveryService, PropertyDiscoveryService>();
        services.AddScoped<IOwnerDiscoveryService, OwnerDiscoveryService>();
        return services;
    }
}
