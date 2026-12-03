using AIRealty.Application.Services;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class ListingPayloadNormalizerTests
{
    private readonly ListingPayloadNormalizer _normalizer = new();

    [Fact]
    public void NormalizesCanonicalScaledFields()
    {
        var result = _normalizer.Normalize("""
            {
              "title": "  Офис  ",
              "dealType": "Lease",
              "listingStatus": "Active",
              "priceMinor": 12500000,
              "currencyCode": "rub",
              "pricePeriod": "Month",
              "areaHundredthsSqm": 12575,
              "latitudeE6": 55_750_000,
              "longitudeE6": 37_610_000
            }
            """);

        Assert.True(result.IsValid);
        Assert.NotNull(result.Fields);
        Assert.Equal("Офис", result.Fields.Title);
        Assert.Equal(12_500_000, result.Fields.PriceMinor);
        Assert.Equal("RUB", result.Fields.CurrencyCode);
        Assert.Equal(12_575, result.Fields.AreaHundredthsSqm);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("")]
    public void RejectsMalformedOrNonObjectPayload(string payload)
    {
        var result = _normalizer.Normalize(payload);
        Assert.False(result.IsValid);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void RejectsInvalidScaledValuesAndMissingCurrency()
    {
        var result = _normalizer.Normalize("""
            {
              "priceMinor": -1,
              "areaHundredthsSqm": 0,
              "floorsTotal": -2
            }
            """);

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, error => error.Contains("negative", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Contains("greater than zero", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Contains("currencyCode is required", StringComparison.Ordinal));
    }
}
