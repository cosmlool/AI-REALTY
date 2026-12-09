using System.Net;
using System.Security.Cryptography;
using System.Text;
using AIRealty.Integrations.Sources;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class OpenStreetMapPbfDownloaderTests
{
    [Fact]
    public async Task DownloadsExtractAndVerifiesChecksumBeforePromotingFile()
    {
        var payload = Encoding.UTF8.GetBytes("small-test-pbf-payload");
        var md5 = Convert.ToHexString(MD5.HashData(payload)).ToLowerInvariant();
        var handler = new FakeHttpMessageHandler((request, _) =>
        {
            if (request.RequestUri!.AbsoluteUri == OpenStreetMapPbfDownloader.ChecksumUrl)
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent($"{md5}  central-fed-district-latest.osm.pbf") });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) });
        });

        var directory = Path.Combine(Path.GetTempPath(), "AI-REALTY-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var client = new HttpClient(handler);
            var result = await new OpenStreetMapPbfDownloader(client, directory).EnsureLatestAsync(CancellationToken.None);
            Assert.True(result.WasDownloaded);
            Assert.Equal(payload.Length, result.FileSizeBytes);
            Assert.Equal(md5, result.Md5);
            Assert.Equal(payload, await File.ReadAllBytesAsync(result.FilePath));
            Assert.False(File.Exists(result.FilePath + ".download"));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task ReusesExistingFileWhenRemoteChecksumIsUnchanged()
    {
        var payload = Encoding.UTF8.GetBytes("cached-test-pbf");
        var md5 = Convert.ToHexString(MD5.HashData(payload)).ToLowerInvariant();
        var directory = Path.Combine(Path.GetTempPath(), "AI-REALTY-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "central-fed-district-latest.osm.pbf");
        await File.WriteAllBytesAsync(path, payload);
        try
        {
            var handler = new FakeHttpMessageHandler((request, _) =>
            {
                Assert.Equal(OpenStreetMapPbfDownloader.ChecksumUrl, request.RequestUri!.AbsoluteUri);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent($"{md5}  central-fed-district-latest.osm.pbf") });
            });
            using var client = new HttpClient(handler);
            var result = await new OpenStreetMapPbfDownloader(client, directory).EnsureLatestAsync(CancellationToken.None);
            Assert.False(result.WasDownloaded);
            Assert.Equal(path, result.FilePath);
            Assert.Equal(1, handler.RequestCount);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task RejectsChecksumMismatchAndKeepsPreviousFileUntouched()
    {
        var oldPayload = Encoding.UTF8.GetBytes("previous-valid-pbf");
        var newPayload = Encoding.UTF8.GetBytes("corrupt-new-pbf");
        var directory = Path.Combine(Path.GetTempPath(), "AI-REALTY-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "central-fed-district-latest.osm.pbf");
        await File.WriteAllBytesAsync(path, oldPayload);
        try
        {
            var handler = new FakeHttpMessageHandler((request, _) =>
            {
                if (request.RequestUri!.AbsoluteUri == OpenStreetMapPbfDownloader.ChecksumUrl)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = new StringContent(new string('a', 32)) });
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new ByteArrayContent(newPayload) });
            });
            using var client = new HttpClient(handler);
            var downloader = new OpenStreetMapPbfDownloader(client, directory);
            await Assert.ThrowsAsync<InvalidDataException>(() => downloader.EnsureLatestAsync(CancellationToken.None));
            Assert.Equal(oldPayload, await File.ReadAllBytesAsync(path));
            Assert.False(File.Exists(path + ".download"));
        }
        finally { Directory.Delete(directory, true); }
    }

    private sealed class FakeHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        public int RequestCount { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            RequestCount++;
            return responder(request, cancellationToken);
        }
    }
}
