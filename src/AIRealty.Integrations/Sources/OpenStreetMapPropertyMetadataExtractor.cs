using System.Globalization;
using System.Text.Json;

namespace AIRealty.Integrations.Sources;

public sealed record OpenStreetMapPropertyMetadata(
    string? AddressText,
    string? Region,
    string? City,
    string? District,
    long? ApproxAreaHundredthsSqm);

/// <summary>
/// Extracts only explicitly mapped OSM address tags and measured polygon footprint area.
/// Missing tags remain null; no address or administrative value is inferred.
/// </summary>
public static class OpenStreetMapPropertyMetadataExtractor
{
    public static OpenStreetMapPropertyMetadata Extract(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return Empty;

        try
        {
            using var document = JsonDocument.Parse(rawJson);
            var root = document.RootElement;
            if (!root.TryGetProperty("tags", out var tags) || tags.ValueKind != JsonValueKind.Object)
                return Empty;

            var fullAddress = ReadTag(tags, "addr:full");
            var street = ReadTag(tags, "addr:street");
            var houseNumber = ReadTag(tags, "addr:housenumber");
            var place = ReadTag(tags, "addr:place");
            var address = fullAddress;
            if (address is null && street is not null)
                address = houseNumber is null ? street : $"{street}, {houseNumber}";
            address ??= place;

            var region = ReadTag(tags, "addr:state") ?? ReadTag(tags, "state");
            var city = ReadTag(tags, "addr:city");
            var district = ReadTag(tags, "addr:suburb") ??
                           ReadTag(tags, "addr:district") ??
                           ReadTag(tags, "addr:city_district");

            long? area = null;
            if (root.TryGetProperty("geometry_area_m2", out var areaElement) &&
                areaElement.ValueKind == JsonValueKind.Number &&
                areaElement.TryGetDouble(out var areaSquareMeters) &&
                double.IsFinite(areaSquareMeters) && areaSquareMeters > 0 &&
                areaSquareMeters <= long.MaxValue / 100d)
            {
                area = checked((long)Math.Round(areaSquareMeters * 100d, MidpointRounding.AwayFromZero));
                if (area <= 0) area = null;
            }

            return new OpenStreetMapPropertyMetadata(address, region, city, district, area);
        }
        catch (JsonException)
        {
            return Empty;
        }
    }

    private static OpenStreetMapPropertyMetadata Empty { get; } = new(null, null, null, null, null);

    private static string? ReadTag(JsonElement tags, string key)
    {
        if (!tags.TryGetProperty(key, out var value) || value.ValueKind != JsonValueKind.String)
            return null;
        var text = value.GetString()?.Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }
}
