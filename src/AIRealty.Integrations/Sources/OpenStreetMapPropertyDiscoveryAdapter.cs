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

    public event Action<OpenStreetMapImportProgress>? ProgressChanged;

    public string Key => "openstreetmap-central-fed-district";
    public string DisplayName => "OpenStreetMap — коммерческие объекты Москвы и Московской области";

    public async Task<DiscoveryPage<PropertyDiscoveryRecord>> DiscoverAsync(
        PropertyDiscoveryRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // A null cursor means PropertyDiscoveryService is starting a new collection run.
        // Re-check Geofabrik's checksum once for that run so a long-lived app can discover
        // a newly published daily extract. Subsequent pages keep the verified snapshot.
        if (request.ContinuationCursor is null)
        {
            await _loadLock.WaitAsync(cancellationToken);
            try
            {
                _snapshotPath = null;
                _loadedMd5 = null;
                _featureCount = 0;
            }
            finally
            {
                _loadLock.Release();
            }
        }

        await EnsureSnapshotLoadedAsync(cancellationToken);

        var checksum = _loadedMd5 ?? throw new InvalidOperationException("The OpenStreetMap snapshot is not initialized.");
        var path = _snapshotPath ?? throw new InvalidOperationException("The OpenStreetMap snapshot path is not initialized.");
        var page = await snapshotStore.ReadPageAsync(
            path, checksum, request.ContinuationCursor, request.PageSize, cancellationToken);

        var records = page.Features.Select(feature =>
        {
            var metadata = OpenStreetMapPropertyMetadataExtractor.Extract(feature.RawJson);
            return new PropertyDiscoveryRecord(
                feature.ExternalRecordId,
                feature.SourceUrl,
                feature.DisplayName,
                feature.PropertyType,
                metadata.AddressText,
                metadata.Region,
                metadata.City,
                metadata.District,
                feature.LatitudeE6,
                feature.LongitudeE6,
                metadata.ApproxAreaHundredthsSqm,
                feature.RawJson,
                feature.ObservedAtUtc);
        }).ToArray();

        return new DiscoveryPage<PropertyDiscoveryRecord>(records, page.NextCursor, page.HasMore, []);
    }

    private void ReportProgress(OpenStreetMapImportProgress progress) => ProgressChanged?.Invoke(progress);

    private async Task EnsureSnapshotLoadedAsync(CancellationToken cancellationToken)
    {
        if (_snapshotPath is not null)
            return;

        await _loadLock.WaitAsync(cancellationToken);
        try
        {
            if (_snapshotPath is not null)
                return;

            var progress = new Progress<OpenStreetMapImportProgress>(ReportProgress);
            ReportProgress(new OpenStreetMapImportProgress("Starting", "Подготавливаю импорт OpenStreetMap..."));
            var download = await downloader.EnsureLatestAsync(cancellationToken, progress);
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
                    ReportProgress(new OpenStreetMapImportProgress("Ready", $"Использую готовый локальный снимок: {_featureCount:N0} объектов.", _featureCount, _featureCount, "features"));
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
            ReportProgress(new OpenStreetMapImportProgress("Scanning", "Формирую проверенный снимок объектов. Это может занять время..."));
            await snapshotStore.BuildAsync(
                snapshotPath,
                download.Md5,
                (onFeature, ct) => scanner.ScanAsync(
                    download.FilePath, workingDirectory, DateTimeOffset.UtcNow, onFeature, ct, progress),
                cancellationToken, progress);

            _featureCount = await snapshotStore.GetFeatureCountAsync(snapshotPath, download.Md5, cancellationToken);
            _snapshotPath = snapshotPath;
            _loadedMd5 = download.Md5;
            ReportProgress(new OpenStreetMapImportProgress("Ready", $"Локальный снимок готов: {_featureCount:N0} объектов.", _featureCount, _featureCount, "features"));
        }
        finally
        {
            _loadLock.Release();
        }
    }
}
