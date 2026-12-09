using AIRealty.Application.Abstractions;
using AIRealty.Application.Contracts;

namespace AIRealty.Integrations.Sources;

/// <summary>
/// Exposes the disk-scanned OSM regional extract through the common paged property-discovery contract.
/// The scanner emits only features inside the validated Moscow and Moscow Oblast administrative polygons.
/// </summary>
public sealed class OpenStreetMapPropertyDiscoveryAdapter(
    OpenStreetMapPbfDownloader downloader,
    OpenStreetMapPbfFeatureScanner scanner,
    OpenStreetMapFeatureSnapshotStore snapshotStore) : IPropertyDiscoveryAdapter
{
    private readonly SemaphoreSlim _loadLock = new(1, 1);
    private string? _snapshotPath;
    private string? _loadedMd5;
    private int _featureCount;

    public string Key => "openstreetmap-central-fed-district";
    public string DisplayName => "OpenStreetMap — коммерческие объекты Москвы и Московской области";

    public async Task<DiscoveryPage<PropertyDiscoveryRecord>> DiscoverAsync(
        PropertyDiscoveryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        await EnsureSnapshotLoadedAsync(cancellationToken);

        var checksum = _loadedMd5 ?? throw new InvalidOperationException("The OpenStreetMap snapshot is not initialized.");
        var path = _snapshotPath ?? throw new InvalidOperationException("The OpenStreetMap snapshot path is not initialized.");
        var page = await snapshotStore.ReadPageAsync(
            path, checksum, request.ContinuationCursor, request.PageSize, cancellationToken);

        var records = page.Features.Select(feature => new PropertyDiscoveryRecord(
            feature.ExternalRecordId,
            feature.SourceUrl,
            feature.DisplayName,
            feature.PropertyType,
            null,
            null,
            null,
            null,
            feature.LatitudeE6,
            feature.LongitudeE6,
            null,
            feature.RawJson,
            feature.ObservedAtUtc)).ToArray();

        return new DiscoveryPage<PropertyDiscoveryRecord>(records, page.NextCursor, page.HasMore, []);
    }

    private async Task EnsureSnapshotLoadedAsync(CancellationToken cancellationToken)
    {
        if (_snapshotPath is not null)
            return;

        await _loadLock.WaitAsync(cancellationToken);
        try
        {
            if (_snapshotPath is not null)
                return;

            var download = await downloader.EnsureLatestAsync(cancellationToken);
            var directory = Path.GetDirectoryName(download.FilePath)
                ?? throw new InvalidOperationException("The OpenStreetMap download directory is unavailable.");
            var snapshotPath = Path.Combine(directory, $"features-{download.Md5}.sqlite");

            if (File.Exists(snapshotPath))
            {
                try
                {
                    _featureCount = await snapshotStore.GetFeatureCountAsync(snapshotPath, download.Md5, cancellationToken);
                    _snapshotPath = snapshotPath;
                    _loadedMd5 = download.Md5;
                    return;
                }
                catch (Microsoft.Data.Sqlite.SqliteException)
                {
                    File.Delete(snapshotPath);
                }
                catch (InvalidDataException)
                {
                    File.Delete(snapshotPath);
                }
            }

            var workingDirectory = Path.Combine(directory, "scan-work");
            await snapshotStore.BuildAsync(
                snapshotPath,
                download.Md5,
                (onFeature, ct) => scanner.ScanAsync(
                    download.FilePath, workingDirectory, DateTimeOffset.UtcNow, onFeature, ct),
                cancellationToken);

            _featureCount = await snapshotStore.GetFeatureCountAsync(snapshotPath, download.Md5, cancellationToken);
            _snapshotPath = snapshotPath;
            _loadedMd5 = download.Md5;
        }
        finally
        {
            _loadLock.Release();
        }
    }
}
