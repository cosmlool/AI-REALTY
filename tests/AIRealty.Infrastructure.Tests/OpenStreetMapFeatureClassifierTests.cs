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
