using AIRealty.Application.Contracts;

namespace AIRealty.Application.Abstractions;

public interface IOwnerDiscoveryAdapter
{
    string Key { get; }
    string DisplayName { get; }
    Task<IReadOnlyList<OwnerDiscoveryRecord>> DiscoverAsync(
        OwnerDiscoveryRequest request,
        CancellationToken cancellationToken);
}
