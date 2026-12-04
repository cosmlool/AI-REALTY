using Xunit;
using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;
using AIRealty.Application.Services;

namespace AIRealty.Infrastructure.Tests;

public sealed class SourceAdapterCatalogTests
{
    [Fact]
    public void ResolvesCapabilitiesByCaseInsensitiveStableKey()
    {
        var adapter = new HybridTestAdapter();
        var catalog = new SourceAdapterCatalog([adapter]);

        Assert.True(catalog.TryGetListingAdapter("CITY-DATA", out var listing));
        Assert.Same(adapter, listing);
        Assert.True(catalog.TryGetPropertyDiscoveryAdapter("city-data", out var property));
        Assert.Same(adapter, property);
        Assert.True(catalog.TryGetOwnerDiscoveryAdapter(" City-Data ", out var owner));
        Assert.Same(adapter, owner);
        Assert.Single(catalog.GetAll());
    }

    [Fact]
    public void ReturnsFalseForMissingKeyOrUnsupportedCapability()
    {
        var catalog = new SourceAdapterCatalog([new ListingOnlyTestAdapter()]);

        Assert.False(catalog.TryGetListingAdapter("missing", out _));
        Assert.False(catalog.TryGetPropertyDiscoveryAdapter("listing-only", out _));
        Assert.False(catalog.TryGetOwnerDiscoveryAdapter("listing-only", out _));
    }

    [Fact]
    public void RejectsDuplicateKeysIgnoringCase()
    {
        var adapters = new ISourceAdapterDescriptor[]
        {
            new ListingOnlyTestAdapter(),
            new DuplicateListingTestAdapter()
        };

        Assert.Throws<ArgumentException>(() => new SourceAdapterCatalog(adapters));
    }

    private sealed class HybridTestAdapter :
        ISourceAdapter,
        IPropertyDiscoveryAdapter,
        IOwnerDiscoveryAdapter
    {
        public string Key => "city-data";
        public string DisplayName => "City open data";

        public Task<SourceFetchBatch> FetchAsync(SourceFetchRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new SourceFetchBatch([], null, false, []));

        public Task<DiscoveryPage<PropertyDiscoveryRecord>> DiscoverAsync(
            PropertyDiscoveryRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new DiscoveryPage<PropertyDiscoveryRecord>([], null, false, []));

        Task<DiscoveryPage<OwnerDiscoveryRecord>> IOwnerDiscoveryAdapter.DiscoverAsync(
            OwnerDiscoveryRequest request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new DiscoveryPage<OwnerDiscoveryRecord>([], null, false, []));
    }

    private sealed class ListingOnlyTestAdapter : ISourceAdapter
    {
        public string Key => "listing-only";
        public string DisplayName => "Listing only";

        public Task<SourceFetchBatch> FetchAsync(SourceFetchRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new SourceFetchBatch([], null, false, []));
    }

    private sealed class DuplicateListingTestAdapter : ISourceAdapter
    {
        public string Key => "LISTING-ONLY";
        public string DisplayName => "Duplicate";

        public Task<SourceFetchBatch> FetchAsync(SourceFetchRequest request, CancellationToken cancellationToken) =>
            Task.FromResult(new SourceFetchBatch([], null, false, []));
    }
}
