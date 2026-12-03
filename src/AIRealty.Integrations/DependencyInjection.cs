using Microsoft.Extensions.DependencyInjection;

namespace AIRealty.Integrations;

public static class DependencyInjection
{
    public static IServiceCollection AddIntegrations(this IServiceCollection services)
    {
        // Adapters are registered here as they are implemented and reviewed.
        return services;
    }
}
