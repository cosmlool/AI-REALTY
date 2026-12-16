using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using OsmSharp;
using OsmSharp.Streams;

namespace AIRealty.Integrations.Sources;

public sealed record OpenStreetMapFeature(
    string ExternalRecordId, string SourceUrl, string DisplayName, string PropertyType,
    int LatitudeE6, int LongitudeE6, string RawJson, DateTimeOffset ObservedAtUtc);

public sealed record OpenStreetMapScanResult(long NodesIndexed, int FeaturesEmitted, int WaysSkippedWithoutGeometry);

/// <summary>
/// Disk-backed multi-pass PBF scanner. It resolves Moscow and Moscow Oblast administrative
/// relations before emitting any commercial feature; contributor metadata is never copied.
/// </summary>
public sealed class OpenStreetMapPbfFeatureScanner
{
    private readonly OpenStreetMapFeatureClassifier _classifier = new();

    public async Task<OpenStreetMapScanResult> ScanAsync(
        string pbfPath, string workingDirectory, DateTimeOffset snapshotUtc,
        Func<OpenStreetMapFeature, CancellationToken, Task> onFeature, CancellationToken cancellationToken,
        IProgress<OpenStreetMapImportProgress>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pbfPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(workingDirectory);
        ArgumentNullException.ThrowIfNull(onFeature);
        if (!File.Exists(pbfPath)) throw new FileNotFoundException("OpenStreetMap PBF file was not found.", pbfPath);
        Directory.CreateDirectory(workingDirectory);
        var indexPath = Path.Combine(workingDirectory, $"osm-node-index-{Guid.NewGuid():N}.sqlite");
        long indexedNodes = 0;
        var skippedWays = 0;
        var emitted = 0;
        var boundaryDiagnostics = new List<Dictionary<string, object?>>();
        var scanFailure = (string?)null;

        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = indexPath, Mode = SqliteOpenMode.ReadWriteCreate, Cache = SqliteCacheMode.Private
            }.ToString();
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(cancellationToken);
            await CreateStagingSchemaAsync(connection, cancellationToken);

            // Pass 1: index node coordinates and collect only the two target admin_level=4 relations.
            progress?.Report(new OpenStreetMapImportProgress("Indexing", "Читаю PBF: индексирую координаты и ищу границы Москвы и Московской области..."));
            using (var file = OpenPbf(pbfPath))
            using (var source = new PBFOsmStreamSource(file))
            using (var transaction = connection.BeginTransaction())
            {
                foreach (var geo in source)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (geo is Node node && node.Id is not null && node.Latitude is not null && node.Longitude is not null)
                    {
                        await InsertNodeAsync(connection, transaction, node, cancellationToken);
                        indexedNodes++;
                        if (indexedNodes % 100_000 == 0)
                            progress?.Report(new OpenStreetMapImportProgress("Indexing", $"Проиндексировано узлов: {indexedNodes:N0}.", indexedNodes, null, "nodes"));
                    }
                    else if (geo is Relation relation && relation.Id is not null)
                    {
                        await InsertRelationMemberEdgesAsync(connection, transaction, relation, cancellationToken);
                        var tags = ReadTags(relation);
                        if (!OpenStreetMapAdministrativeRelationSelector.TryIdentify(tags, out var region))
                            continue;
                        var memberDiagnostics = (relation.Members ?? []).GroupBy(member =>
                            $"{member.Type}:{member.Role?.Trim().ToLowerInvariant() ?? string.Empty}")
                            .ToDictionary(group => group.Key, group => group.Count());
                        var diagnostic = new Dictionary<string, object?>
                        {
                            ["relationId"] = relation.Id.Value,
                            ["name"] = region.Name,
                            ["iso3166_2"] = region.Iso3166_2,
                            ["memberCounts"] = memberDiagnostics,
                            ["directOuterWays"] = (relation.Members ?? []).Count(member => member.Type == OsmGeoType.Way && string.Equals(member.Role, "outer", StringComparison.OrdinalIgnoreCase)),
                            ["directInnerWays"] = (relation.Members ?? []).Count(member => member.Type == OsmGeoType.Way && string.Equals(member.Role, "inner", StringComparison.OrdinalIgnoreCase)),
                            ["nestedRelations"] = (relation.Members ?? []).Count(member => member.Type == OsmGeoType.Relation)
                        };
                        boundaryDiagnostics.Add(diagnostic);
                        progress?.Report(new OpenStreetMapImportProgress("BoundaryDiagnostics",
                            $"Найдена граница {region.Name}: relation/{relation.Id.Value}; outer ways: {diagnostic["directOuterWays"]}, inner ways: {diagnostic["directInnerWays"]}, вложенных relations: {diagnostic["nestedRelations"]}."));
                        await InsertAdministrativeRelationAsync(connection, transaction, relation, region, cancellationToken);
                    }
                }
                transaction.Commit();
            }

            // Expand nested multipolygon/boundary relations before the way pass. The expansion
            // is disk-backed and cycle-safe; no approximate geometry fallback is permitted.
            var expandedRelations = await ExpandNestedBoundaryRelationsAsync(connection, cancellationToken);
            foreach (var diagnostic in boundaryDiagnostics)
                diagnostic["expandedNestedRelations"] = expandedRelations.GetValueOrDefault(
                    Convert.ToInt64(diagnostic["relationId"], CultureInfo.InvariantCulture));

            // Boundary way IDs are few; load their relation roles once instead of querying SQLite for every PBF way.
            var boundaryWayReferences = await LoadBoundaryWayReferencesAsync(connection, cancellationToken);

            // Pass 2: retain ways belonging to target boundary relations and stage candidate features on disk.
            progress?.Report(new OpenStreetMapImportProgress("Staging", "Второй проход PBF: собираю контуры границ и коммерческие объекты..."));
            using (var file = OpenPbf(pbfPath))
            using (var source = new PBFOsmStreamSource(file))
            using (var transaction = connection.BeginTransaction())
            {
                foreach (var geo in source)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (geo is Node node && node.Id is not null && node.Latitude is not null && node.Longitude is not null)
                    {
                        var tags = ReadTags(node);
                        var type = _classifier.Classify(tags, true);
                        if (type is not null)
                            await StageFeatureAsync(connection, transaction,
                                CreateFeature("node", node.Id.Value, tags, type, node.Latitude.Value, node.Longitude.Value, snapshotUtc),
                                cancellationToken);
                    }
                    else if (geo is Way way && way.Id is not null)
                    {
                        if (boundaryWayReferences.TryGetValue(way.Id.Value, out var references))
                            await CaptureBoundaryWayAsync(connection, transaction, way, references, cancellationToken);
                        var tags = ReadTags(way);
                        var type = _classifier.Classify(tags, false);
                        if (type is null) continue;
                        var coordinates = await ResolveWayCoordinatesAsync(connection, way.Nodes ?? [], cancellationToken);
                        var centroid = OpenStreetMapPolygonGeometry.TryGetCentroid(coordinates);
                        if (centroid is null) { skippedWays++; continue; }
                        await StageFeatureAsync(connection, transaction,
                            CreateFeature("way", way.Id.Value, tags, type, centroid.Value.Latitude,
                                centroid.Value.Longitude, snapshotUtc,
                                OpenStreetMapPolygonGeometry.TryGetAreaSquareMeters(coordinates)), cancellationToken);
                    }
                }
                transaction.Commit();
            }

            // No feature is emitted until both administrative geometries have been resolved and validated.
            progress?.Report(new OpenStreetMapImportProgress("Filtering", "Проверяю точное попадание объектов в административные полигоны..."));
            var boundaries = await BuildAdministrativeBoundariesAsync(connection, boundaryDiagnostics, progress, cancellationToken);
            using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT external_id, source_url, display_name, property_type, latitude_e6,
                           longitude_e6, raw_json, observed_utc
                    FROM staged_features ORDER BY element_type, element_id;
                    """;
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var latitude = reader.GetInt32(4) / 1_000_000d;
                    var longitude = reader.GetInt32(5) / 1_000_000d;
                    if (!boundaries.Any(region => region.Contains(latitude, longitude)))
                        continue;

                    var feature = new OpenStreetMapFeature(
                        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                        reader.GetInt32(4), reader.GetInt32(5), reader.GetString(6),
                        DateTimeOffset.Parse(reader.GetString(7), CultureInfo.InvariantCulture,
                            DateTimeStyles.RoundtripKind));
                    await onFeature(feature, cancellationToken);
                    emitted++;
                    if (emitted % 1_000 == 0)
                        progress?.Report(new OpenStreetMapImportProgress("Filtering", $"В границах Москвы и области найдено объектов: {emitted:N0}.", emitted, null, "features"));
                }
            }

            await connection.CloseAsync();
            progress?.Report(new OpenStreetMapImportProgress("ScanComplete", $"Сканирование завершено. Найдено объектов: {emitted:N0}.", emitted, emitted, "features"));
            return new OpenStreetMapScanResult(indexedNodes, emitted, skippedWays);
        }
        catch (Exception exception)
        {
            scanFailure = exception.Message;
            throw;
        }
        finally
        {
            try
            {
                Directory.CreateDirectory(workingDirectory);
                var report = JsonSerializer.Serialize(new
                {
                    generatedUtc = DateTimeOffset.UtcNow,
                    pbfPath,
                    indexedNodes,
                    stagedFeatures = await CountStagedFeaturesSafeAsync(indexPath),
                    featuresEmitted = emitted,
                    waysSkippedWithoutGeometry = skippedWays,
                    relations = boundaryDiagnostics,
                    failure = scanFailure
                }, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(Path.Combine(workingDirectory, "boundary-diagnostics-latest.json"), report, CancellationToken.None);
            }
            catch
            {
                // Diagnostics must never mask the original scan result or failure.
            }
            SqliteConnection.ClearAllPools();
            if (File.Exists(indexPath)) File.Delete(indexPath);
            if (File.Exists(indexPath + "-journal")) File.Delete(indexPath + "-journal");
            if (File.Exists(indexPath + "-wal")) File.Delete(indexPath + "-wal");
            if (File.Exists(indexPath + "-shm")) File.Delete(indexPath + "-shm");
        }
    }

    private static async Task<int?> CountStagedFeaturesSafeAsync(string indexPath)
    {
        if (!File.Exists(indexPath)) return null;
        try
        {
            var builder = new SqliteConnectionStringBuilder { DataSource = indexPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
            await using var connection = new SqliteConnection(builder.ToString());
            await connection.OpenAsync(CancellationToken.None);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM staged_features;";
            return Convert.ToInt32(await command.ExecuteScalarAsync(CancellationToken.None), CultureInfo.InvariantCulture);
        }
        catch { return null; }
    }

    private static FileStream OpenPbf(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.SequentialScan);

    private static async Task CreateStagingSchemaAsync(SqliteConnection connection, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            PRAGMA journal_mode=OFF;
            PRAGMA synchronous=OFF;
            PRAGMA temp_store=FILE;
            CREATE TABLE nodes(id INTEGER PRIMARY KEY, latitude REAL NOT NULL, longitude REAL NOT NULL);
            CREATE TABLE admin_relations(id INTEGER PRIMARY KEY, name TEXT NOT NULL, iso_code TEXT NOT NULL);
            CREATE TABLE admin_members(relation_id INTEGER NOT NULL, way_id INTEGER NOT NULL, role TEXT NOT NULL,
                PRIMARY KEY(relation_id, way_id, role));
            CREATE TABLE relation_member_edges(parent_relation_id INTEGER NOT NULL, member_type INTEGER NOT NULL,
                member_id INTEGER NOT NULL, role TEXT NOT NULL,
                PRIMARY KEY(parent_relation_id, member_type, member_id, role));
            CREATE INDEX ix_relation_member_edges_parent ON relation_member_edges(parent_relation_id);
            CREATE INDEX ix_admin_members_way ON admin_members(way_id);
            CREATE TABLE admin_way_nodes(relation_id INTEGER NOT NULL, way_id INTEGER NOT NULL, role TEXT NOT NULL,
                sequence INTEGER NOT NULL, node_id INTEGER NOT NULL,
                PRIMARY KEY(relation_id, way_id, sequence));
            CREATE TABLE staged_features(element_type TEXT NOT NULL, element_id INTEGER NOT NULL,
                external_id TEXT NOT NULL, source_url TEXT NOT NULL, display_name TEXT NOT NULL,
                property_type TEXT NOT NULL, latitude_e6 INTEGER NOT NULL, longitude_e6 INTEGER NOT NULL,
                raw_json TEXT NOT NULL, observed_utc TEXT NOT NULL,
                PRIMARY KEY(element_type, element_id));
            """;
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task InsertNodeAsync(SqliteConnection connection, SqliteTransaction transaction,
        Node node, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT OR REPLACE INTO nodes(id, latitude, longitude) VALUES($id, $lat, $lon);";
        command.Parameters.AddWithValue("$id", node.Id!.Value);
        command.Parameters.AddWithValue("$lat", node.Latitude!.Value);
        command.Parameters.AddWithValue("$lon", node.Longitude!.Value);
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task InsertRelationMemberEdgesAsync(SqliteConnection connection,
        SqliteTransaction transaction, Relation relation, CancellationToken ct)
    {
        foreach (var member in relation.Members ?? [])
        {
            if (member.Type is not (OsmGeoType.Way or OsmGeoType.Relation)) continue;
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT OR IGNORE INTO relation_member_edges(parent_relation_id, member_type, member_id, role) VALUES($parent, $type, $id, $role);";
            command.Parameters.AddWithValue("$parent", relation.Id!.Value);
            command.Parameters.AddWithValue("$type", (int)member.Type);
            command.Parameters.AddWithValue("$id", member.Id);
            command.Parameters.AddWithValue("$role", member.Role?.Trim().ToLowerInvariant() ?? string.Empty);
            await command.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task<Dictionary<long, int>> ExpandNestedBoundaryRelationsAsync(
        SqliteConnection connection, CancellationToken ct)
    {
        var roots = new List<long>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id FROM admin_relations ORDER BY id;";
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) roots.Add(reader.GetInt64(0));
        }

        var expandedCounts = new Dictionary<long, int>();
        foreach (var root in roots)
        {
            var queue = new Queue<(long RelationId, string InheritedRole, HashSet<long> Path)>();
            queue.Enqueue((root, string.Empty, new HashSet<long> { root }));
            var visited = new HashSet<(long RelationId, string Role)>();
            var expanded = 0;
            while (queue.Count > 0)
            {
                ct.ThrowIfCancellationRequested();
                var current = queue.Dequeue();
                if (!visited.Add((current.RelationId, current.InheritedRole))) continue;
                var members = new List<(OsmGeoType Type, long Id, string Role)>();
                await using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT member_type, member_id, role FROM relation_member_edges WHERE parent_relation_id=$parent ORDER BY member_id;";
                    command.Parameters.AddWithValue("$parent", current.RelationId);
                    await using var reader = await command.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                        members.Add(((OsmGeoType)reader.GetInt32(0), reader.GetInt64(1), reader.GetString(2)));
                }

                var nested = new List<(long Id, string Role)>();
                foreach (var member in members)
                {
                    if (!OpenStreetMapNestedRelationRoleResolver.TryResolve(current.InheritedRole, member.Role, out var effectiveRole))
                        continue;
                    if (member.Type == OsmGeoType.Way)
                    {
                        if (effectiveRole is not ("outer" or "inner")) continue;
                        await using var insert = connection.CreateCommand();
                        insert.CommandText = "INSERT OR IGNORE INTO admin_members(relation_id, way_id, role) VALUES($root, $way, $role);";
                        insert.Parameters.AddWithValue("$root", root);
                        insert.Parameters.AddWithValue("$way", member.Id);
                        insert.Parameters.AddWithValue("$role", effectiveRole);
                        await insert.ExecuteNonQueryAsync(ct);
                    }
                    else if (member.Type == OsmGeoType.Relation &&
                             (effectiveRole is "outer" or "inner") && !current.Path.Contains(member.Id))
                    {
                        nested.Add((member.Id, effectiveRole));
                    }
                }

                foreach (var item in nested)
                {
                    var path = new HashSet<long>(current.Path) { item.Id };
                    queue.Enqueue((item.Id, item.Role, path));
                    expanded++;
                }
            }
            expandedCounts[root] = expanded;
        }
        return expandedCounts;
    }

    private static async Task InsertAdministrativeRelationAsync(SqliteConnection connection,
        SqliteTransaction transaction, Relation relation, OpenStreetMapAdministrativeRegion region, CancellationToken ct)
    {
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO admin_relations(id, name, iso_code) VALUES($id, $name, $iso);";
            command.Parameters.AddWithValue("$id", relation.Id!.Value);
            command.Parameters.AddWithValue("$name", region.Name);
            command.Parameters.AddWithValue("$iso", region.Iso3166_2);
            await command.ExecuteNonQueryAsync(ct);
        }

        foreach (var member in relation.Members ?? [])
        {
            if (member.Type != OsmGeoType.Way) continue;
            var role = member.Role?.Trim().ToLowerInvariant();
            if (role is not ("outer" or "inner")) continue;
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "INSERT INTO admin_members(relation_id, way_id, role) VALUES($relation, $way, $role);";
            command.Parameters.AddWithValue("$relation", relation.Id.Value);
            command.Parameters.AddWithValue("$way", member.Id);
            command.Parameters.AddWithValue("$role", role);
            await command.ExecuteNonQueryAsync(ct);
        }
    }

    private static async Task<Dictionary<long, List<(long RelationId, string Role)>>> LoadBoundaryWayReferencesAsync(
        SqliteConnection connection, CancellationToken ct)
    {
        var result = new Dictionary<long, List<(long RelationId, string Role)>>();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT way_id, relation_id, role FROM admin_members ORDER BY way_id;";
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var wayId = reader.GetInt64(0);
            if (!result.TryGetValue(wayId, out var references))
                result[wayId] = references = [];
            references.Add((reader.GetInt64(1), reader.GetString(2)));
        }
        return result;
    }

    private static async Task CaptureBoundaryWayAsync(SqliteConnection connection, SqliteTransaction transaction,
        Way way, IReadOnlyList<(long RelationId, string Role)> references, CancellationToken ct)
    {
        foreach (var reference in references)
        {
            var sequence = 0;
            foreach (var nodeId in way.Nodes ?? [])
            {
                await using var insert = connection.CreateCommand();
                insert.Transaction = transaction;
                insert.CommandText = """
                    INSERT INTO admin_way_nodes(relation_id, way_id, role, sequence, node_id)
                    VALUES($relation, $way, $role, $sequence, $node);
                    """;
                insert.Parameters.AddWithValue("$relation", reference.RelationId);
                insert.Parameters.AddWithValue("$way", way.Id!.Value);
                insert.Parameters.AddWithValue("$role", reference.Role);
                insert.Parameters.AddWithValue("$sequence", sequence++);
                insert.Parameters.AddWithValue("$node", nodeId);
                await insert.ExecuteNonQueryAsync(ct);
            }
        }
    }

    private static async Task StageFeatureAsync(SqliteConnection connection, SqliteTransaction transaction,
        OpenStreetMapFeature feature, CancellationToken ct)
    {
        var separator = feature.ExternalRecordId.IndexOf('/');
        var elementType = separator < 0 ? "unknown" : feature.ExternalRecordId[..separator];
        var elementId = separator < 0 ? 0L : long.Parse(feature.ExternalRecordId[(separator + 1)..], CultureInfo.InvariantCulture);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT OR REPLACE INTO staged_features(element_type, element_id, external_id, source_url,
                display_name, property_type, latitude_e6, longitude_e6, raw_json, observed_utc)
            VALUES($type, $id, $external, $url, $name, $property, $lat, $lon, $raw, $observed);
            """;
        command.Parameters.AddWithValue("$type", elementType);
        command.Parameters.AddWithValue("$id", elementId);
        command.Parameters.AddWithValue("$external", feature.ExternalRecordId);
        command.Parameters.AddWithValue("$url", feature.SourceUrl);
        command.Parameters.AddWithValue("$name", feature.DisplayName);
        command.Parameters.AddWithValue("$property", feature.PropertyType);
        command.Parameters.AddWithValue("$lat", feature.LatitudeE6);
        command.Parameters.AddWithValue("$lon", feature.LongitudeE6);
        command.Parameters.AddWithValue("$raw", feature.RawJson);
        command.Parameters.AddWithValue("$observed", feature.ObservedAtUtc.ToString("O", CultureInfo.InvariantCulture));
        await command.ExecuteNonQueryAsync(ct);
    }

    private static async Task<List<(double Latitude, double Longitude)>> ResolveWayCoordinatesAsync(
        SqliteConnection connection, IReadOnlyList<long> nodeIds, CancellationToken ct)
    {
        var points = new List<(double Latitude, double Longitude)>(nodeIds.Count);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT latitude, longitude FROM nodes WHERE id=$id;";
        var id = command.Parameters.Add("$id", SqliteType.Integer);
        foreach (var nodeId in nodeIds)
        {
            id.Value = nodeId;
            await using var reader = await command.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct))
                points.Add((reader.GetDouble(0), reader.GetDouble(1)));
        }
        return points;
    }

    private static async Task<IReadOnlyList<OpenStreetMapAdministrativePolygon>> BuildAdministrativeBoundariesAsync(
        SqliteConnection connection, List<Dictionary<string, object?>> diagnostics,
        IProgress<OpenStreetMapImportProgress>? progress, CancellationToken ct)
    {
        var relations = new List<(long Id, string Name, string Iso)>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, name, iso_code FROM admin_relations ORDER BY iso_code, id;";
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
                relations.Add((reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
        }

        var expected = new[] { "RU-MOW", "RU-MOS" };
        foreach (var code in expected)
            if (relations.Count(x => x.Iso == code) != 1)
                throw new InvalidDataException($"Expected exactly one OpenStreetMap administrative relation for {code}; found {relations.Count(x => x.Iso == code)}.");
        if (relations.Any(x => !expected.Contains(x.Iso, StringComparer.Ordinal)))
            throw new InvalidDataException("Unexpected administrative relation was selected for the Moscow regional import.");

        var polygons = new List<OpenStreetMapAdministrativePolygon>(2);
        foreach (var relation in relations)
        {
            var ways = new Dictionary<(string Role, long WayId), List<long>>();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = """
                    SELECT way_id, role, node_id FROM admin_way_nodes
                    WHERE relation_id=$relation ORDER BY way_id, sequence;
                    """;
                command.Parameters.AddWithValue("$relation", relation.Id);
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var key = (reader.GetString(1), reader.GetInt64(0));
                    if (!ways.TryGetValue(key, out var nodes))
                        ways[key] = nodes = [];
                    nodes.Add(reader.GetInt64(2));
                }
            }

            var outerIds = ways.Where(x => x.Key.Role == "outer").Select(x => (IReadOnlyList<long>)x.Value).ToArray();
            var innerIds = ways.Where(x => x.Key.Role == "inner").Select(x => (IReadOnlyList<long>)x.Value).ToArray();
            var outer = OpenStreetMapBoundaryRingAssembler.Assemble(outerIds);
            var inner = OpenStreetMapBoundaryRingAssembler.Assemble(innerIds);
            var diagnostic = diagnostics.Single(item => Convert.ToInt64(item["relationId"], CultureInfo.InvariantCulture) == relation.Id);
            diagnostic["outerWayRows"] = outerIds.Length;
            diagnostic["innerWayRows"] = innerIds.Length;
            diagnostic["outerClosedRings"] = outer.ClosedRings.Count;
            diagnostic["innerClosedRings"] = inner.ClosedRings.Count;
            diagnostic["outerUnclosedSegments"] = outer.UnclosedSegments;
            diagnostic["innerUnclosedSegments"] = inner.UnclosedSegments;
            progress?.Report(new OpenStreetMapImportProgress("BoundaryDiagnostics",
                $"{relation.Name}: outer ways {outerIds.Length}, closed rings {outer.ClosedRings.Count}, unclosed {outer.UnclosedSegments}; inner ways {innerIds.Length}, closed rings {inner.ClosedRings.Count}, unclosed {inner.UnclosedSegments}."));
            if (outer.UnclosedSegments != 0 || inner.UnclosedSegments != 0 || outer.ClosedRings.Count == 0)
                throw new InvalidDataException($"Administrative relation {relation.Iso} (relation/{relation.Id}) has incomplete rings: outer ways={outerIds.Length}, closed={outer.ClosedRings.Count}, unclosed={outer.UnclosedSegments}; inner ways={innerIds.Length}, closed={inner.ClosedRings.Count}, unclosed={inner.UnclosedSegments}. Nested relations={diagnostic["nestedRelations"]}.");

            var outerCoordinates = new List<IReadOnlyList<(double Latitude, double Longitude)>>();
            var innerCoordinates = new List<IReadOnlyList<(double Latitude, double Longitude)>>();
            var missingBoundaryNodes = 0;
            foreach (var ring in outer.ClosedRings)
            {
                var coordinates = await ResolveWayCoordinatesAsync(connection, ring, ct);
                missingBoundaryNodes += ring.Count - coordinates.Count;
                outerCoordinates.Add(coordinates);
            }
            foreach (var ring in inner.ClosedRings)
            {
                var coordinates = await ResolveWayCoordinatesAsync(connection, ring, ct);
                missingBoundaryNodes += ring.Count - coordinates.Count;
                innerCoordinates.Add(coordinates);
            }
            diagnostic["missingBoundaryNodeCoordinates"] = missingBoundaryNodes;
            if (missingBoundaryNodes != 0)
                throw new InvalidDataException($"Administrative relation {relation.Iso} (relation/{relation.Id}) is missing coordinates for {missingBoundaryNodes} boundary node references.");

            polygons.Add(new OpenStreetMapAdministrativePolygon(relation.Name, relation.Iso,
                outerCoordinates, innerCoordinates));
        }

        return polygons;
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
        DateTimeOffset snapshotUtc, double? geometryAreaSquareMeters = null)
    {
        var name = Get(tags, "name") ?? Get(tags, "name:ru") ?? $"{propertyType} OSM {elementType}/{id}";
        var payload = JsonSerializer.Serialize(new
        {
            source = "OpenStreetMap", license = "ODbL-1.0", element_type = elementType,
            element_id = id, snapshot_utc = snapshotUtc.ToUniversalTime(), geometry_area_m2 = geometryAreaSquareMeters, tags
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

public sealed record OpenStreetMapAdministrativeRegion(string Name, string Iso3166_2);

public static class OpenStreetMapAdministrativeRelationSelector
{
    public static bool TryIdentify(
        IReadOnlyDictionary<string, string> tags,
        out OpenStreetMapAdministrativeRegion region)
    {
        ArgumentNullException.ThrowIfNull(tags);
        region = null!;
        if (!EqualsTag(tags, "boundary", "administrative") || !EqualsTag(tags, "admin_level", "4"))
            return false;

        var iso = Get(tags, "ISO3166-2") ?? Get(tags, "ISO3166-2:RU");
        var nameRu = Get(tags, "name:ru");
        var name = Get(tags, "name");
        var identified = iso?.ToUpperInvariant() switch
        {
            "RU-MOW" => ("RU-MOW", "Москва"),
            "RU-MOS" => ("RU-MOS", "Московская область"),
            _ => IdentifyByName(nameRu) ?? IdentifyByName(name)
        };
        if (identified is null) return false;
        region = new OpenStreetMapAdministrativeRegion(nameRu ?? name ?? identified.Value.Item2,
            identified.Value.Item1);
        return true;
    }

    private static (string, string)? IdentifyByName(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "москва" or "moscow" => ("RU-MOW", "Москва"),
            "московская область" or "moscow oblast" or "moscow region" or "moskovskaya oblast" =>
                ("RU-MOS", "Московская область"),
            _ => null
        };

    private static bool EqualsTag(IReadOnlyDictionary<string, string> tags, string key, string expected) =>
        string.Equals(Get(tags, key), expected, StringComparison.OrdinalIgnoreCase);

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
    private const double EarthRadiusMeters = 6_371_008.8;

    public static double? TryGetAreaSquareMeters(
        IReadOnlyList<(double Latitude, double Longitude)> points)
    {
        if (points.Count < 4 || points[0] != points[^1] ||
            points.Any(point => !double.IsFinite(point.Latitude) || !double.IsFinite(point.Longitude) ||
                point.Latitude is < -90 or > 90 || point.Longitude is < -180 or > 180))
            return null;

        var meanLatitude = points.Take(points.Count - 1).Average(point => point.Latitude) * Math.PI / 180d;
        var cosine = Math.Cos(meanLatitude);
        if (!double.IsFinite(cosine) || Math.Abs(cosine) < 1e-8)
            return null;

        double twiceArea = 0;
        for (var index = 0; index < points.Count - 1; index++)
        {
            var first = points[index];
            var second = points[index + 1];
            var x1 = EarthRadiusMeters * first.Longitude * Math.PI / 180d * cosine;
            var y1 = EarthRadiusMeters * first.Latitude * Math.PI / 180d;
            var x2 = EarthRadiusMeters * second.Longitude * Math.PI / 180d * cosine;
            var y2 = EarthRadiusMeters * second.Latitude * Math.PI / 180d;
            twiceArea += x1 * y2 - x2 * y1;
        }

        var area = Math.Abs(twiceArea) / 2d;
        return double.IsFinite(area) && area > 0 ? area : null;
    }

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
