using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace AIRealty.Integrations.Sources;

public sealed record OpenStreetMapPbfDownloadResult(string FilePath, long FileSizeBytes, string Md5, bool WasDownloaded);

/// <summary>Downloads the public Geofabrik Central Federal District extract and verifies it before promotion.</summary>
public sealed class OpenStreetMapPbfDownloader
{
    public const string PbfUrl = "https://download.geofabrik.de/russia/central-fed-district-latest.osm.pbf";
    public const string ChecksumUrl = PbfUrl + ".md5";
    private const long MaximumFileSizeBytes = 5L * 1024 * 1024 * 1024;
    private static readonly SemaphoreSlim DownloadLock = new(1, 1);
    private readonly HttpClient _httpClient;
    private readonly string _storageDirectory;

    public OpenStreetMapPbfDownloader(HttpClient httpClient, string? storageDirectory = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _storageDirectory = storageDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AI-REALTY", "OpenStreetMap");
    }

    public async Task<OpenStreetMapPbfDownloadResult> EnsureLatestAsync(CancellationToken cancellationToken)
    {
        await DownloadLock.WaitAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(_storageDirectory);
            var targetPath = Path.Combine(_storageDirectory, "central-fed-district-latest.osm.pbf");
            var checksumText = await _httpClient.GetStringAsync(ChecksumUrl, cancellationToken);
            var expectedMd5 = ParseChecksum(checksumText);

            if (File.Exists(targetPath))
            {
                var existingMd5 = await ComputeMd5Async(targetPath, cancellationToken);
                if (string.Equals(existingMd5, expectedMd5, StringComparison.OrdinalIgnoreCase))
                {
                    var existingInfo = new FileInfo(targetPath);
                    return new OpenStreetMapPbfDownloadResult(targetPath, existingInfo.Length, existingMd5, false);
                }
            }

            var temporaryPath = targetPath + ".download";
            try
            {
                using var response = await _httpClient.GetAsync(PbfUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentLength is > MaximumFileSizeBytes)
                    throw new InvalidDataException("The OpenStreetMap extract exceeds the 5 GB safety limit.");

                await using (var source = await response.Content.ReadAsStreamAsync(cancellationToken))
                await using (var destination = new FileStream(temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                    1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
                {
                    await source.CopyToAsync(destination, 1024 * 1024, cancellationToken);
                    await destination.FlushAsync(cancellationToken);
                }

                var downloadedInfo = new FileInfo(temporaryPath);
                if (downloadedInfo.Length == 0 || downloadedInfo.Length > MaximumFileSizeBytes)
                    throw new InvalidDataException("The downloaded OpenStreetMap extract has an invalid size.");

                var actualMd5 = await ComputeMd5Async(temporaryPath, cancellationToken);
                if (!string.Equals(actualMd5, expectedMd5, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The OpenStreetMap extract checksum does not match Geofabrik's MD5 file.");

                File.Move(temporaryPath, targetPath, true);
                return new OpenStreetMapPbfDownloadResult(targetPath, downloadedInfo.Length, actualMd5, true);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
            }
        }
        finally { DownloadLock.Release(); }
    }

    private static string ParseChecksum(string content)
    {
        var match = Regex.Match(content ?? string.Empty, @"\b([0-9a-fA-F]{32})\b");
        if (!match.Success) throw new InvalidDataException("Geofabrik returned an invalid MD5 checksum document.");
        return match.Groups[1].Value.ToLowerInvariant();
    }

    private static async Task<string> ComputeMd5Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        var hash = await MD5.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }
}
