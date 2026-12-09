using AIRealty.Integrations.Sources;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class OpenStreetMapFeatureSnapshotStoreTests
{
    [Fact]
    public async Task BuildsAtomicDiskSnapshotAndReadsStablePages()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AI-REALTY-OSM-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "snapshot.sqlite");
        const string checksum = "0123456789abcdef0123456789abcdef";
        var store = new OpenStreetMapFeatureSnapshotStore();

        try
        {
            await store.BuildAsync(path, checksum, async (add, ct) =>
            {
                for (var index = 1; index <= 3; index++)
                {
                    var feature = new OpenStreetMapFeature(
                        $"node/{index}", $"https://www.openstreetmap.org/node/{index}",
                        $"Объект {index}", "Офисное здание", 55_000_000 + index, 37_000_000 + index,
                        $"{{\"id\":{index}}}", DateTimeOffset.UnixEpoch.AddDays(index));
                    await add(feature, ct);
                }
            }, CancellationToken.None);

            Assert.True(File.Exists(path));
            Assert.Equal(3, await store.GetFeatureCountAsync(path, checksum, CancellationToken.None));

            var first = await store.ReadPageAsync(path, checksum, null, 2, CancellationToken.None);
            Assert.Equal(2, first.Features.Count);
            Assert.True(first.HasMore);
            Assert.Equal($"{checksum}|2", first.NextCursor);
            Assert.Equal("node/1", first.Features[0].ExternalRecordId);

            var second = await store.ReadPageAsync(path, checksum, first.NextCursor, 2, CancellationToken.None);
            Assert.Single(second.Features);
            Assert.False(second.HasMore);
            Assert.Null(second.NextCursor);
            Assert.Equal("node/3", second.Features[0].ExternalRecordId);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task DoesNotPromotePartialSnapshotWhenPopulationFails()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AI-REALTY-OSM-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "snapshot.sqlite");
        var store = new OpenStreetMapFeatureSnapshotStore();

        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                store.BuildAsync(path, "checksum", (_, _) => throw new InvalidOperationException("Synthetic scan failure."),
                    CancellationToken.None));

            Assert.False(File.Exists(path));
            Assert.Empty(Directory.GetFiles(directory, "*.building"));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task RejectsSnapshotWithDifferentChecksum()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AI-REALTY-OSM-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "snapshot.sqlite");
        var store = new OpenStreetMapFeatureSnapshotStore();

        try
        {
            await store.BuildAsync(path, "expected", (_, _) => Task.CompletedTask, CancellationToken.None);
            await Assert.ThrowsAsync<InvalidDataException>(() =>
                store.GetFeatureCountAsync(path, "different", CancellationToken.None));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task CancellationDuringPopulationRemovesPartialSnapshot()
    {
        var directory = Path.Combine(Path.GetTempPath(), "AI-REALTY-OSM-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "snapshot.sqlite");
        var store = new OpenStreetMapFeatureSnapshotStore();
        using var cancellation = new CancellationTokenSource();

        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                store.BuildAsync(path, "checksum", async (add, ct) =>
                {
                    var feature = new OpenStreetMapFeature(
                        "node/1", "https://www.openstreetmap.org/node/1", "Объект", "Офисное здание",
                        55_000_000, 37_000_000, "{\"id\":1}", DateTimeOffset.UtcNow);
                    await add(feature, ct);
                    cancellation.Cancel();
                    ct.ThrowIfCancellationRequested();
                }, cancellation.Token));

            Assert.False(File.Exists(path));
            Assert.Empty(Directory.GetFiles(directory, "*.building"));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

}
