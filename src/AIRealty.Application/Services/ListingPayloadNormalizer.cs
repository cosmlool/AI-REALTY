using System.Globalization;
using System.Text.Json;
using AIRealty.Application.Contracts;

namespace AIRealty.Application.Services;

/// <summary>
/// Reads the adapter-neutral listing payload contract. Numeric values are already scaled:
/// priceMinor is the currency's minor unit and areaHundredthsSqm is 1/100 m².
/// Source-specific adapters are responsible for mapping their source fields to this contract.
/// </summary>
public sealed class ListingPayloadNormalizer
{
    public ListingNormalizationResult Normalize(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
            return Invalid("Payload is empty.");

        try
        {
            using var document = JsonDocument.Parse(rawJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object)
                return Invalid("Payload root must be a JSON object.");

            var root = document.RootElement;
            var errors = new List<string>();
            var price = ReadInt64(root, "priceMinor", errors);
            var area = ReadInt64(root, "areaHundredthsSqm", errors);
            var floorsTotal = ReadInt32(root, "floorsTotal", errors);
            var latitude = ReadInt32(root, "latitudeE6", errors);
            var longitude = ReadInt32(root, "longitudeE6", errors);

            if (price is < 0) errors.Add("priceMinor must not be negative.");
            if (area is <= 0) errors.Add("areaHundredthsSqm must be greater than zero.");
            if (floorsTotal is <= 0) errors.Add("floorsTotal must be greater than zero.");
            if (latitude is < -90_000_000 or > 90_000_000) errors.Add("latitudeE6 is outside valid latitude range.");
            if (longitude is < -180_000_000 or > 180_000_000) errors.Add("longitudeE6 is outside valid longitude range.");

            var currency = ReadString(root, "currencyCode")?.ToUpperInvariant();
            if (currency is not null && (currency.Length != 3 || currency.Any(c => c is < 'A' or > 'Z')))
                errors.Add("currencyCode must be a three-letter ISO-style code.");

            var dealType = ReadString(root, "dealType") ?? "Unknown";
            if (dealType is not ("Lease" or "Sale" or "Unknown"))
                errors.Add("dealType must be Lease, Sale or Unknown.");

            var listingStatus = ReadString(root, "listingStatus") ?? "Unknown";
            if (listingStatus is not ("Active" or "Inactive" or "Removed" or "Unknown"))
                errors.Add("listingStatus must be Active, Inactive, Removed or Unknown.");

            var pricePeriod = ReadString(root, "pricePeriod");
            if (pricePeriod is not null && pricePeriod is not ("Month" or "Year" or "Total" or "Unknown"))
                errors.Add("pricePeriod must be Month, Year, Total or Unknown.");

            if (price.HasValue && currency is null)
                errors.Add("currencyCode is required when priceMinor is supplied.");

            if (errors.Count > 0)
                return new ListingNormalizationResult(false, null, errors);

            return new ListingNormalizationResult(true, new NormalizedListingFields(
                ReadString(root, "title"),
                ReadString(root, "description"),
                dealType,
                ReadString(root, "propertyType"),
                listingStatus,
                price,
                currency,
                pricePeriod,
                area,
                ReadString(root, "floor"),
                floorsTotal,
                ReadString(root, "addressText"),
                ReadString(root, "region"),
                ReadString(root, "city"),
                ReadString(root, "district"),
                latitude,
                longitude), []);
        }
        catch (JsonException)
        {
            return Invalid("Payload is not valid JSON.");
        }
    }

    private static ListingNormalizationResult Invalid(string error) =>
        new(false, null, [error]);

    private static string? ReadString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind != JsonValueKind.String)
            return null;
        var text = value.GetString()?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    private static long? ReadInt64(JsonElement root, string name, List<string> errors)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number))
            return number;
        errors.Add($"{name} must be an integer in the documented scaled unit.");
        return null;
    }

    private static int? ReadInt32(JsonElement root, string name, List<string> errors)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;
        errors.Add($"{name} must be a 32-bit integer.");
        return null;
    }
}
