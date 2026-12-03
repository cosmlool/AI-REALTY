using AIRealty.Application.Contracts;

namespace AIRealty.Application.Abstractions;

public interface IPropertyDiscoveryAdapter : ISourceAdapterDescriptor
{
    Task<IReadOnlyList<PropertyDiscoveryRecord>> DiscoverAsync(
        PropertyDiscoveryRequest request,
        CancellationToken cancellationToken);
}
