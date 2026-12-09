using System.Text.Json;
using Microsoft.Data.Sqlite;
using OsmSharp;
using OsmSharp.Streams;

namespace AIRealty.Integrations.Sources;

public sealed record OpenStreetMapFeature(
    string ExternalRecordId, string SourceUrl, string DisplayName, string PropertyType,
    int LatitudeE6, int LongitudeE6, string RawJson, DateTimeOffset ObservedAtUtc);

public sealed record OpenStreetMapScanResult(long NodesIndexed, int FeaturesEmitted, int WaysSkippedWithoutGeometry);

/// <summary>Two-pass PBF scanner. Node coordinates are indexed on disk; contributor metadata is not copied.</summary>
public sealed class OpenStreetMapPbfFeatureScanner
{
    private readonly OpenStreetMapFeatureClassifier _classifier = new();

    public async Task<OpenStreetMapScanResult> ScanAsync(
        string pbfPath, string workingDirectory, DateTimeOffset snapshotUtc,
        Func<OpenStreetMapFeature, CancellationToken, Task> onFeature, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pbfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(onFeature);
        if (!File.Exists(pbfPath)) throw new FileNotFoundException("OpenStreetMap PBF file was not found.", pbfPath);
        Directory.CreateDirectory(workingDirectory);
        var indexPath = Path.Combine(workingDirectory, $"osm-node-index-{Guid.NewGuid():N}.sqlite");
        long indexedNodes = 0;
        var emitted = 0;
        var skippedWays = 0;

        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = indexPath, Mode = SqliteOpenMode.ReadWriteCreate, Cache = SqliteCacheMode.Private
            }.ToString();
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await using (var setup = connection.CreateCommand())
            {
                setup.CommandText = """
                    PRAGMA journal_mode=OFF;
                    PRAGMA synchronous=OFF;
                    PRAGMA temp_store=FILE;
                    CREATE TABLE nodes(id INTEGER PRIMARY KEY, latitude REAL NOT NULL, longitude REAL NOT NULL);
                    """;
                await setup.ExecuteNonQueryAsync(cancellationToken);
            }

            // Pass one: stream all node coordinates to a temporary on-disk index.
            using (var file = new FileStream(pbfPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan))
            using (var source = new PBFOsmStreamSource(file))
            using (var transaction = connection.BeginTransaction())
            using (var insert = connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = "INSERT OR REPLACE INTO nodes(id, latitude, longitude) VALUES($id, $lat, $lon);";
                var id = insert.Parameters.Add("$id", SqliteType.Integer);
                var lat = insert.Parameters.Add("$lat", SqliteType.Real);
                var lon = insert.Parameters.Add("$lon", SqliteType.Real);
                foreach (var geo in source)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (geo is not Node node || node.Id is null || node.Latitude is null || node.Longitude is null) continue;
                    id.Value = node.Id.Value; lat.Value = node.Latitude.Value; lon.Value = node.Longitude.Value;
                    await insert.ExecuteNonQueryAsync(cancellationToken);
                    indexedNodes++;
                }
                transaction.Commit();
            }

            // Pass two: commercial POI nodes and tagged commercial/industrial building ways.
            using (var file = new FileStream(pbfPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan))
            using (var source = new PBFOsmStreamSource(file))
            using (var lookup = connection.CreateCommand())
            {
                lookup.CommandText = "SELECT latitude, longitude FROM nodes WHERE id=$id;";
                var id = lookup.Parameters.Add("$id", SqliteType.Integer);
                foreach (var geo in source)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (geo is Node node && node.Id is not null && node.Latitude is not null && node.Longitude is not null)
                    {
                        var tags = ReadTags(node);
                        var type = _classifier.Classify(tags, true);
                        if (type is null) continue;
                        await onFeature(CreateFeature("node", node.Id.Value, tags, type,
                            node.Latitude.Value, node.Longitude.Value, snapshotUtc), cancellationToken);
                        emitted++;
                    }
                    else if (geo is Way way && way.Id is not null)
                    {
                        var tags = ReadTags(way);
                        var type = _classifier.Classify(tags, false);
                        if (type is null) continue;
                        var coordinates = new List<(double Latitude, double Longitude)>();
                        foreach (var nodeId in way.Nodes ?? [])
                        {
                            id.Value = nodeId;
                            await using var reader = await lookup.ExecuteReaderAsync(cancellationToken);
                            if (await reader.ReadAsync(cancellationToken))
                                coordinates.Add((reader.GetDouble(0), reader.GetDouble(1)));
                        }
                        var centroid = OpenStreetMapPolygonGeometry.TryGetCentroid(coordinates);
                        if (centroid is null) { skippedWays++; continue; }
                        await onFeature(CreateFeature("way", way.Id.Value, tags, type,
                            centroid.Value.Latitude, centroid.Value.Longitude, snapshotUtc), cancellationToken);
                        emitted++;
                    }
                }
            }

            await connection.CloseAsync();
            return new OpenStreetMapScanResult(indexedNodes, emitted, skippedWays);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(indexPath)) File.Delete(indexPath);
            if (File.Exists(indexPath + "-journal")) File.Delete(indexPath + "-journal");
        }
    }

    private static Dictionary<string, string> ReadTags(OsmGeo geo)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (geo.Tags is not null)
            foreach (var tag in geo.Tags) result[tag.Key] = tag.Value;
        return result;
    }

    private static OpenStreetMapFeature CreateFeature(string elementType, long id,
        IReadOnlyDictionary<string, string> tags, string propertyType, double latitude, double longitude,
        DateTimeOffset snapshotUtc)
    {
        var name = Get(tags, "name") ?? Get(tags, "name:ru") ?? $"{propertyType} OSM {elementType}/{id}";
        var payload = JsonSerializer.Serialize(new
        {
            source = "OpenStreetMap", license = "ODbL-1.0", element_type = elementType,
            element_id = id, snapshot_utc = snapshotUtc.ToUniversalTime(), tags
        });
        return new OpenStreetMapFeature($"{elementType}/{id}",
            $"https://www.openstreetmap.org/{elementType}/{id}", name, propertyType,
            checked((int)Math.Round(latitude * 1_000_000, MidpointRounding.AwayFromZero)),
            checked((int)Math.Round(longitude * 1_000_000, MidpointRounding.AwayFromZero)),
            payload, snapshotUtc.ToUniversalTime());
    }

    private static string? Get(IReadOnlyDictionary<string, string> tags, string key) =>
        tags.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
}

public sealed class OpenStreetMapFeatureClassifier
{
    private static readonly HashSet<string> CommercialBuildings = new(StringComparer.OrdinalIgnoreCase)
    {
        "commercial", "industrial", "warehouse", "retail", "office",
        "supermarket", "department_store", "hangar", "service"
    };
    private static readonly HashSet<string> CommercialLandUses = new(StringComparer.OrdinalIgnoreCase)
    { "commercial", "industrial", "retail" };

    public string? Classify(IReadOnlyDictionary<string, string> tags, bool isNode)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var building = Get(tags, "building");
        var office = Get(tags, "office");
        var shop = Get(tags, "shop");
        var industrial = Get(tags, "industrial");
        var landuse = Get(tags, "landuse");
        if (isNode)
        {
            if (shop is not null) return "Коммерческая точка";
            if (office is not null) return "Офисная точка";
            return null;
        }
        if (building is not null && CommercialBuildings.Contains(building))
            return building.ToLowerInvariant() switch
            {
                "office" => "Офисное здание",
                "retail" or "supermarket" or "department_store" => "Торговое здание",
                "warehouse" or "hangar" => "Складское здание",
                "industrial" => "Промышленное здание",
                _ => "Коммерческое здание"
            };
        if (building is not null && (office is not null || shop is not null || industrial is not null))
            return office is not null ? "Офисное здание" :
                industrial is not null ? "Промышленное здание" : "Торговое здание";
        if (CommercialLandUses.Contains(landuse ?? string.Empty)) return "Коммерческий земельный участок";
        return null;
    }

    private static string? Get(IReadOnlyDictionary<string, string> tags, string key) =>
        tags.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value) &&
        !string.Equals(value, "no", StringComparison.OrdinalIgnoreCase) ? value.Trim() : null;
}

public static class OpenStreetMapPolygonGeometry
{
    public static (double Latitude, double Longitude)? TryGetCentroid(
        IReadOnlyList<(double Latitude, double Longitude)> points)
    {
        if (points.Count < 4 || points[0] != points[^1]) return null;
        double twiceArea = 0, centroidX = 0, centroidY = 0;
        for (var i = 0; i < points.Count - 1; i++)
        {
            var x1 = points[i].Longitude; var y1 = points[i].Latitude;
            var x2 = points[i + 1].Longitude; var y2 = points[i + 1].Latitude;
            var cross = x1 * y2 - x2 * y1;
            twiceArea += cross; centroidX += (x1 + x2) * cross; centroidY += (y1 + y2) * cross;
        }
        if (Math.Abs(twiceArea) < 1e-12) return null;
        var longitude = centroidX / (3 * twiceArea);
        var latitude = centroidY / (3 * twiceArea);
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) ||
            latitude is < -90 or > 90 || longitude is < -180 or > 180) return null;
        return (latitude, longitude);
    }
}
