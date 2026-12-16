using AIRealty.Integrations.Sources;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class OpenStreetMapFeatureClassifierTests
{
    private readonly OpenStreetMapFeatureClassifier _classifier = new();

    [Theory]
    [InlineData("building", "office", false, "Офисное здание")]
    [InlineData("building", "warehouse", false, "Складское здание")]
    [InlineData("building", "retail", false, "Торговое здание")]
    [InlineData("building", "industrial", false, "Промышленное здание")]
    [InlineData("shop", "supermarket", true, "Коммерческая точка")]
    [InlineData("office", "company", true, "Офисная точка")]
    public void ClassifiesCommercialFeatures(string key, string value, bool isNode, string expected) =>
        Assert.Equal(expected, _classifier.Classify(new Dictionary<string, string> { [key] = value }, isNode));

    [Fact]
    public void IgnoresResidentialAndUnclassifiedFeatures()
    {
        Assert.Null(_classifier.Classify(new Dictionary<string, string> { ["building"] = "apartments" }, false));
        Assert.Null(_classifier.Classify(new Dictionary<string, string> { ["amenity"] = "school" }, true));
        Assert.Null(_classifier.Classify(new Dictionary<string, string> { ["shop"] = "no" }, true));
    }

    [Fact]
    public void RecognizesCommercialLandUseAsSeparateCandidateType() =>
        Assert.Equal("Коммерческий земельный участок",
            _classifier.Classify(new Dictionary<string, string> { ["landuse"] = "commercial" }, false));
}

public sealed class OpenStreetMapPolygonGeometryTests
{
    [Fact]
    public void CalculatesCentroidOfClosedRectangle()
    {
        var points = new[] { (55.0, 37.0), (55.0, 37.2), (55.2, 37.2), (55.2, 37.0), (55.0, 37.0) };
        var centroid = OpenStreetMapPolygonGeometry.TryGetCentroid(points);
        Assert.NotNull(centroid);
        Assert.Equal(55.1, centroid.Value.Latitude, 6);
        Assert.Equal(37.1, centroid.Value.Longitude, 6);
    }

    [Fact]
    public void RejectsOpenOrDegenerateWays()
    {
        Assert.Null(OpenStreetMapPolygonGeometry.TryGetCentroid(new[] { (55.0, 37.0), (55.0, 37.2), (55.2, 37.2) }));
        Assert.Null(OpenStreetMapPolygonGeometry.TryGetCentroid(new[] { (55.0, 37.0), (55.1, 37.1), (55.2, 37.2), (55.0, 37.0) }));
    }
}


public sealed class OpenStreetMapBoundaryRingAssemblerTests
{
    [Fact]
    public void JoinsSegmentsInEitherDirectionIntoClosedRing()
    {
        var result = OpenStreetMapBoundaryRingAssembler.Assemble(new IReadOnlyList<long>[]
        {
            new long[] { 1, 2, 3 },
            new long[] { 4, 3 },
            new long[] { 4, 1 }
        });

        Assert.Equal(0, result.UnclosedSegments);
        var ring = Assert.Single(result.ClosedRings);
        Assert.Equal(new long[] { 1, 2, 3, 4, 1 }, ring);
    }

    [Fact]
    public void PreservesWayThatIsAlreadyClosed()
    {
        var result = OpenStreetMapBoundaryRingAssembler.Assemble(new IReadOnlyList<long>[]
        {
            new long[] { 1, 2, 3, 4, 1 }
        });

        Assert.Equal(0, result.UnclosedSegments);
        Assert.Single(result.ClosedRings);
    }

    [Fact]
    public void CountsDegenerateClosedWayAsUnclosed()
    {
        var result = OpenStreetMapBoundaryRingAssembler.Assemble(new IReadOnlyList<long>[]
        {
            new long[] { 1, 2, 1 }
        });

        Assert.Empty(result.ClosedRings);
        Assert.Equal(1, result.UnclosedSegments);
    }

    [Fact]
    public void DoesNotInventMissingBoundarySegments()
    {
        var result = OpenStreetMapBoundaryRingAssembler.Assemble(new IReadOnlyList<long>[]
        {
            new long[] { 1, 2, 3 },
            new long[] { 5, 6 }
        });

        Assert.Empty(result.ClosedRings);
        Assert.Equal(2, result.UnclosedSegments);
    }
}

public sealed class OpenStreetMapAdministrativePolygonTests
{
    private static readonly IReadOnlyList<(double Latitude, double Longitude)> Outer =
        new (double, double)[] { (55, 37), (55, 38), (56, 38), (56, 37), (55, 37) };
    private static readonly IReadOnlyList<(double Latitude, double Longitude)> Hole =
        new (double, double)[] { (55.2, 37.2), (55.2, 37.4), (55.4, 37.4), (55.4, 37.2), (55.2, 37.2) };

    [Fact]
    public void ContainsPointsInsideOuterRing()
    {
        var polygon = new OpenStreetMapAdministrativePolygon("Москва", "RU-MOW", new[] { Outer }, Array.Empty<IReadOnlyList<(double, double)>>());
        Assert.True(polygon.Contains(55.5, 37.5));
        Assert.False(polygon.Contains(56.5, 37.5));
    }

    [Fact]
    public void ExcludesInnerRingsAndIncludesOuterBoundary()
    {
        var polygon = new OpenStreetMapAdministrativePolygon("Москва", "RU-MOW", new[] { Outer }, new[] { Hole });
        Assert.False(polygon.Contains(55.3, 37.3));
        Assert.True(polygon.Contains(55.0, 37.5));
        Assert.False(polygon.Contains(double.NaN, 37.5));
    }

    [Fact]
    public void RejectsOpenOuterRing()
    {
        Assert.Throws<ArgumentException>(() =>
            new OpenStreetMapAdministrativePolygon("Москва", "RU-MOW",
                new[] { (IReadOnlyList<(double, double)>)new (double, double)[] { (55, 37), (56, 38) } },
                Array.Empty<IReadOnlyList<(double, double)>>()));
    }
}


public sealed class OpenStreetMapAdministrativeRelationSelectorTests
{
    [Theory]
    [InlineData("RU-MOW", "Москва", "RU-MOW")]
    [InlineData("RU-MOS", "Московская область", "RU-MOS")]
    [InlineData(null, "Москва", "RU-MOW")]
    [InlineData(null, "Moscow Oblast", "RU-MOS")]
    public void IdentifiesOnlyTargetLevelFourAdministrativeRelations(
        string? iso, string name, string expected)
    {
        var tags = new Dictionary<string, string>
        {
            ["boundary"] = "administrative",
            ["admin_level"] = "4",
            ["name:ru"] = name
        };
        if (iso is not null) tags["ISO3166-2"] = iso;

        Assert.True(OpenStreetMapAdministrativeRelationSelector.TryIdentify(tags, out var region));
        Assert.Equal(expected, region.Iso3166_2);
    }

    [Theory]
    [InlineData("administrative", "6", "RU-MOW")]
    [InlineData("political", "4", "RU-MOW")]
    [InlineData("administrative", "4", "RU-TUL")]
    [InlineData("administrative", "4", "Тульская область")]
    public void RejectsWrongLevelBoundaryOrUnrelatedRegion(
        string boundary, string level, string isoOrName)
    {
        var tags = new Dictionary<string, string>
        {
            ["boundary"] = boundary,
            ["admin_level"] = level,
            ["ISO3166-2"] = isoOrName,
            ["name:ru"] = isoOrName
        };

        Assert.False(OpenStreetMapAdministrativeRelationSelector.TryIdentify(tags, out _));
    }
}


public sealed class OpenStreetMapNestedRelationRoleResolverTests
{
    [Theory]
    [InlineData("", "outer", true, "outer")]
    [InlineData("", "inner", true, "inner")]
    [InlineData("outer", "", true, "outer")]
    [InlineData("inner", "", true, "inner")]
    [InlineData("outer", "inner", true, "inner")]
    [InlineData("inner", "outer", true, "outer")]
    [InlineData("", "subarea", false, "")]
    [InlineData("", "", false, "")]
    public void ResolvesNestedOuterAndInnerRoles(
        string inherited, string member, bool expected, string expectedRole)
    {
        var result = OpenStreetMapNestedRelationRoleResolver.TryResolve(inherited, member, out var role);
        Assert.Equal(expected, result);
        Assert.Equal(expectedRole, role);
    }
}


public sealed class OpenStreetMapPropertyMetadataExtractorTests
{
    [Fact]
    public void ExtractsExplicitAddressTagsAndApproximateFootprintArea()
    {
        const string raw = """
            {
              "geometry_area_m2": 123.456,
              "tags": {
                "addr:street": "Тверская улица",
                "addr:housenumber": "10",
                "addr:city": "Москва",
                "addr:state": "Москва",
                "addr:suburb": "Тверской"
              }
            }
            """;

        var metadata = OpenStreetMapPropertyMetadataExtractor.Extract(raw);

        Assert.Equal("Тверская улица, 10", metadata.AddressText);
        Assert.Equal("Москва", metadata.Region);
        Assert.Equal("Москва", metadata.City);
        Assert.Equal("Тверской", metadata.District);
        Assert.Equal(12_346, metadata.ApproxAreaHundredthsSqm);
    }

    [Fact]
    public void PrefersFullAddressAndDoesNotInventMissingFields()
    {
        const string raw = """
            {
              "geometry_area_m2": 0,
              "tags": {
                "addr:full": "Москва, улица Пример, 5",
                "addr:street": "Другая улица",
                "addr:housenumber": "1"
              }
            }
            """;

        var metadata = OpenStreetMapPropertyMetadataExtractor.Extract(raw);

        Assert.Equal("Москва, улица Пример, 5", metadata.AddressText);
        Assert.Null(metadata.Region);
        Assert.Null(metadata.City);
        Assert.Null(metadata.District);
        Assert.Null(metadata.ApproxAreaHundredthsSqm);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-json")]
    [InlineData("{\"tags\":[]}")]
    public void ReturnsEmptyMetadataForMissingOrInvalidPayload(string? raw)
    {
        var metadata = OpenStreetMapPropertyMetadataExtractor.Extract(raw);

        Assert.Null(metadata.AddressText);
        Assert.Null(metadata.Region);
        Assert.Null(metadata.City);
        Assert.Null(metadata.District);
        Assert.Null(metadata.ApproxAreaHundredthsSqm);
    }
}

public sealed class OpenStreetMapPolygonAreaTests
{
    [Fact]
    public void CalculatesApproximateAreaForClosedRectangle()
    {
        var points = new[] { (55.0, 37.0), (55.0, 37.001), (55.001, 37.001), (55.001, 37.0), (55.0, 37.0) };

        var area = OpenStreetMapPolygonGeometry.TryGetAreaSquareMeters(points);

        Assert.NotNull(area);
        Assert.InRange(area.Value, 7_000d, 8_000d);
    }

    [Fact]
    public void RejectsOpenDegenerateOrInvalidPolygonArea()
    {
        Assert.Null(OpenStreetMapPolygonGeometry.TryGetAreaSquareMeters(
            new[] { (55.0, 37.0), (55.0, 37.1), (55.1, 37.1) }));
        Assert.Null(OpenStreetMapPolygonGeometry.TryGetAreaSquareMeters(
            new[] { (55.0, 37.0), (55.1, 37.1), (55.2, 37.2), (55.0, 37.0) }));
        Assert.Null(OpenStreetMapPolygonGeometry.TryGetAreaSquareMeters(
            new[] { (double.NaN, 37.0), (55.1, 37.1), (55.2, 37.2), (double.NaN, 37.0) }));
    }
}
