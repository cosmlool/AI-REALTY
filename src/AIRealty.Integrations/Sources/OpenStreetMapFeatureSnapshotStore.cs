using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AIRealty.Integrations.Sources;

public sealed record OpenStreetMapFeatureSnapshotPage(
    IReadOnlyList<OpenStreetMapFeature> Features,
    string? NextCursor,
    bool HasMore,
    int TotalCount);

/// <summary>
/// Persists a completed regional feature scan to a checksum-addressed SQLite snapshot.
/// The temporary database is promoted atomically only after the scan and metadata commit succeed.
/// </summary>
public sealed class OpenStreetMapFeatureSnapshotStore
{
    public async Task BuildAsync(
        string destinationPath,
        string checksum,
        Func<Func<OpenStreetMapFeature, CancellationToken, Task>, CancellationToken, Task> populate,
        CancellationToken cancellationToken, IProgress<OpenStreetMapImportProgress>? progress = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(checksum);
        ArgumentNullException.ThrowIfNull(populate);

        var directory = Path.GetDirectoryName(destinationPath);
        if (string.IsNullOrWhiteSpace(directory))
            throw new ArgumentException("A snapshot directory is required.", nameof(destinationPath));
        Directory.CreateDirectory(directory);

        var temporaryPath = destinationPath + "." + Guid.NewGuid().ToString("N") + ".building";
        try
        {
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = temporaryPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Cache = SqliteCacheMode.Private,
                Pooling = false
            }.ToString();

            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync(cancellationToken);
                await using (var schema = connection.CreateCommand())
                {
                    schema.CommandText = """
                        PRAGMA journal_mode=DELETE;
                        PRAGMA synchronous=NORMAL;
                        CREATE TABLE features(
                            sequence INTEGER PRIMARY KEY,
                            external_id TEXT NOT NULL UNIQUE,
                            source_url TEXT NOT NULL,
                            display_name TEXT NOT NULL,
                            property_type TEXT NOT NULL,
                            latitude_e6 INTEGER NOT NULL,
                            longitude_e6 INTEGER NOT NULL,
                            raw_json TEXT NOT NULL,
                            observed_utc TEXT NOT NULL
                        );
                        CREATE TABLE snapshot_info(
                            id INTEGER PRIMARY KEY CHECK(id = 1),
                            checksum TEXT NOT NULL,
                            feature_count INTEGER NOT NULL,
                            completed_utc TEXT NOT NULL
                        );
                        """;
                    await schema.ExecuteNonQueryAsync(cancellationToken);
                }

                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                await using var insert = connection.CreateCommand();
                insert.Transaction = (SqliteTransaction)transaction;
                insert.CommandText = """
                    INSERT INTO features(external_id, source_url, display_name, property_type,
                        latitude_e6, longitude_e6, raw_json, observed_utc)
                    VALUES($external, $url, $name, $type, $latitude, $longitude, $raw, $observed);
                    """;
                var external = insert.Parameters.Add("$external", SqliteType.Text);
                var url = insert.Parameters.Add("$url", SqliteType.Text);
                var name = insert.Parameters.Add("$name", SqliteType.Text);
                var type = insert.Parameters.Add("$type", SqliteType.Text);
                var latitude = insert.Parameters.Add("$latitude", SqliteType.Integer);
                var longitude = insert.Parameters.Add("$longitude", SqliteType.Integer);
                var raw = insert.Parameters.Add("$raw", SqliteType.Text);
                var observed = insert.Parameters.Add("$observed", SqliteType.Text);
                var sequence = 0;

                async Task AddFeatureAsync(OpenStreetMapFeature feature, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    external.Value = feature.ExternalRecordId;
                    url.Value = feature.SourceUrl;
                    name.Value = feature.DisplayName;
                    type.Value = feature.PropertyType;
                    latitude.Value = feature.LatitudeE6;
                    longitude.Value = feature.LongitudeE6;
                    raw.Value = feature.RawJson;
                    observed.Value = feature.ObservedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
                    await insert.ExecuteNonQueryAsync(ct);
                    sequence++;
                    if (sequence % 1_000 == 0)
                        progress?.Report(new OpenStreetMapImportProgress("Snapshot", $"Сохраняю объекты в локальный SQLite-снимок: {sequence:N0}.", sequence, null, "features"));
                }

                await populate(AddFeatureAsync, cancellationToken);

                await using (var info = connection.CreateCommand())
                {
                    info.Transaction = (SqliteTransaction)transaction;
                    info.CommandText = """
                        INSERT INTO snapshot_info(id, checksum, feature_count, completed_utc)
                        VALUES(1, $checksum, $count, $completed);
                        """;
                    info.Parameters.AddWithValue("$checksum", checksum);
                    info.Parameters.AddWithValue("$count", sequence);
                    info.Parameters.AddWithValue("$completed", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
                    await info.ExecuteNonQueryAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new OpenStreetMapImportProgress("SnapshotPromoting", $"Снимок готов: {new FileInfo(temporaryPath).Length:N0} байт. Публикую его локально..."));
            File.Move(temporaryPath, destinationPath, true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
            if (File.Exists(temporaryPath + "-journal"))
                File.Delete(temporaryPath + "-journal");
        }
    }

    public async Task<int> GetFeatureCountAsync(
        string snapshotPath, string expectedChecksum, CancellationToken cancellationToken)
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = snapshotPath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
                Pooling = false
        }.ToString();
        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT feature_count FROM snapshot_info WHERE id=1 AND checksum=$checksum;";
        command.Parameters.AddWithValue("$checksum", expectedChecksum);
        var result = await command.ExecuteScalarAsync(cancellationToken);
        if (result is not long count || count < 0 || count > int.MaxValue)
            throw new InvalidDataException("The cached OpenStreetMap feature snapshot is incomplete or has a different checksum.");
        return (int)count;
    }

    public async Task<OpenStreetMapFeatureSnapshotPage> ReadPageAsync(
        string snapshotPath, string expectedChecksum, string? cursor, int requestedPageSize,
        CancellationToken cancellationToken)
    {
        var totalCount = await GetFeatureCountAsync(snapshotPath, expectedChecksum, cancellationToken);
        var afterSequence = ReadSequence(cursor, expectedChecksum, totalCount);
        var pageSize = Math.Clamp(requestedPageSize, 1, 100);
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = snapshotPath,
            Mode = SqliteOpenMode.ReadOnly,
            Cache = SqliteCacheMode.Private,
                Pooling = false
        }.ToString();

        var features = new List<OpenStreetMapFeature>(pageSize);
        long lastSequence = afterSequence;
        await using (var connection = new SqliteConnection(connectionString))
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                SELECT sequence, external_id, source_url, display_name, property_type,
                       latitude_e6, longitude_e6, raw_json, observed_utc
                FROM features
                WHERE sequence > $after
                ORDER BY sequence
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$after", afterSequence);
            command.Parameters.AddWithValue("$limit", pageSize);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                lastSequence = reader.GetInt64(0);
                features.Add(new OpenStreetMapFeature(
                    reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
                    reader.GetInt32(5), reader.GetInt32(6), reader.GetString(7),
                    DateTimeOffset.Parse(reader.GetString(8), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)));
            }
        }

        var hasMore = lastSequence < totalCount;
        return new OpenStreetMapFeatureSnapshotPage(
            features,
            hasMore ? $"{expectedChecksum}|{lastSequence.ToString(CultureInfo.InvariantCulture)}" : null,
            hasMore,
            totalCount);
    }

    private static long ReadSequence(string? cursor, string checksum, int totalCount)
    {
        if (string.IsNullOrWhiteSpace(cursor))
            return 0;

        var separator = cursor.LastIndexOf('|');
        if (separator <= 0 ||
            !string.Equals(cursor[..separator], checksum, StringComparison.OrdinalIgnoreCase) ||
            !long.TryParse(cursor[(separator + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var sequence) ||
            sequence < 0 || sequence > totalCount)
            return 0;

        return sequence;
    }
}
