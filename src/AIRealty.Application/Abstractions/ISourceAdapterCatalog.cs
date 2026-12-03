namespace AIRealty.Application.Abstractions;

/// <summary>Resolves the capabilities registered for a source key.</summary>
public interface ISourceAdapterCatalog
{
    IReadOnlyCollection<ISourceAdapterDescriptor> GetAll();
    bool TryGetListingAdapter(string key, out ISourceAdapter? adapter);
    bool TryGetPropertyDiscoveryAdapter(string key, out IPropertyDiscoveryAdapter? adapter);
    bool TryGetOwnerDiscoveryAdapter(string key, out IOwnerDiscoveryAdapter? adapter);
}
