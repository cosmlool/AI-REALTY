using AIRealty.Application.Contracts;

namespace AIRealty.Application.Abstractions;

public interface IPropertyDiscoveryAdapter : ISourceAdapterDescriptor
{
    Task<DiscoveryPage<PropertyDiscoveryRecord>> DiscoverAsync(
        PropertyDiscoveryRequest request,
        CancellationToken cancellationToken);
}
