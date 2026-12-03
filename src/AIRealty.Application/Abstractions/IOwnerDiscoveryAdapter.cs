using AIRealty.Application.Contracts;

namespace AIRealty.Application.Abstractions;

public interface IOwnerDiscoveryAdapter : ISourceAdapterDescriptor
{
    Task<IReadOnlyList<OwnerDiscoveryRecord>> DiscoverAsync(
        OwnerDiscoveryRequest request,
        CancellationToken cancellationToken);
}
