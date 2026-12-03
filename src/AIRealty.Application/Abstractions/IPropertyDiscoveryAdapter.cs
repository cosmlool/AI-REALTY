using AIRealty.Application.Contracts;

namespace AIRealty.Application.Abstractions;

public interface IPropertyDiscoveryAdapter
{
    string Key { get; }
    string DisplayName { get; }
    Task<IReadOnlyList<PropertyDiscoveryRecord>> DiscoverAsync(
        PropertyDiscoveryRequest request,
        CancellationToken cancellationToken);
}
