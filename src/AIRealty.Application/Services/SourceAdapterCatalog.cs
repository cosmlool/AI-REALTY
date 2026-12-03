using AIRealty.Application.Abstractions;

namespace AIRealty.Application.Services;

/// <summary>
/// In-memory registry for built-in adapters. A single adapter instance may expose
/// more than one capability while retaining one stable source key.
/// </summary>
public sealed class SourceAdapterCatalog : ISourceAdapterCatalog
{
    private readonly IReadOnlyDictionary<string, ISourceAdapterDescriptor> _adapters;

    public SourceAdapterCatalog(IEnumerable<ISourceAdapterDescriptor> adapters)
    {
        ArgumentNullException.ThrowIfNull(adapters);

        var registered = new Dictionary<string, ISourceAdapterDescriptor>(StringComparer.OrdinalIgnoreCase);
        foreach (var adapter in adapters)
        {
            ArgumentNullException.ThrowIfNull(adapter);
            if (string.IsNullOrWhiteSpace(adapter.Key))
                throw new ArgumentException("Every source adapter must have a non-empty key.", nameof(adapters));
            if (string.IsNullOrWhiteSpace(adapter.DisplayName))
                throw new ArgumentException($"Adapter '{adapter.Key}' must have a display name.", nameof(adapters));
            if (!registered.TryAdd(adapter.Key.Trim(), adapter))
                throw new ArgumentException($"Duplicate source adapter key '{adapter.Key}'. Keys are case-insensitive.", nameof(adapters));
        }

        _adapters = registered;
    }

    public IReadOnlyCollection<ISourceAdapterDescriptor> GetAll() => _adapters.Values.ToArray();

    public bool TryGetListingAdapter(string key, out ISourceAdapter? adapter)
    {
        adapter = Find(key) as ISourceAdapter;
        return adapter is not null;
    }

    public bool TryGetPropertyDiscoveryAdapter(string key, out IPropertyDiscoveryAdapter? adapter)
    {
        adapter = Find(key) as IPropertyDiscoveryAdapter;
        return adapter is not null;
    }

    public bool TryGetOwnerDiscoveryAdapter(string key, out IOwnerDiscoveryAdapter? adapter)
    {
        adapter = Find(key) as IOwnerDiscoveryAdapter;
        return adapter is not null;
    }

    private ISourceAdapterDescriptor? Find(string key) =>
        !string.IsNullOrWhiteSpace(key) && _adapters.TryGetValue(key.Trim(), out var adapter)
            ? adapter
            : null;
}
