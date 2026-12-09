namespace AIRealty.Integrations.Sources;

public sealed record OpenStreetMapRingAssemblyResult(
    IReadOnlyList<IReadOnlyList<long>> ClosedRings,
    int UnclosedSegments);

/// <summary>Stitches OSM way fragments into closed rings without inventing missing edges.</summary>
public static class OpenStreetMapBoundaryRingAssembler
{
    public static OpenStreetMapRingAssemblyResult Assemble(IEnumerable<IReadOnlyList<long>> waySegments)
    {
        ArgumentNullException.ThrowIfNull(waySegments);
        var segments = waySegments
            .Where(segment => segment is not null && segment.Count >= 2)
            .Select(segment => segment.ToList())
            .ToList();
        var closed = segments
            .Where(segment => segment.Count >= 4 && segment[0] == segment[^1])
            .Cast<IReadOnlyList<long>>()
            .ToList();
        var remaining = segments.Where(segment => segment[0] != segment[^1]).ToList();
        var unclosed = segments.Count(segment => segment[0] == segment[^1] && segment.Count < 4);

        while (remaining.Count > 0)
        {
            var ring = remaining[0];
            remaining.RemoveAt(0);
            var guard = 0;
            while (ring[0] != ring[^1] && guard++ <= segments.Count + 1)
            {
                var tail = ring[^1];
                var matchIndex = remaining.FindIndex(segment => segment[0] == tail || segment[^1] == tail);
                if (matchIndex < 0)
                    break;

                var next = remaining[matchIndex];
                remaining.RemoveAt(matchIndex);
                if (next[0] == tail)
                    ring.AddRange(next.Skip(1));
                else
                    ring.AddRange(next.AsEnumerable().Reverse().Skip(1));
            }

            if (ring.Count >= 4 && ring[0] == ring[^1])
                closed.Add(ring);
            else
                unclosed++;
        }

        return new OpenStreetMapRingAssemblyResult(closed, unclosed);
    }
}

public sealed class OpenStreetMapAdministrativePolygon
{
    public OpenStreetMapAdministrativePolygon(
        string name,
        string iso3166_2,
        IReadOnlyList<IReadOnlyList<(double Latitude, double Longitude)>> outerRings,
        IReadOnlyList<IReadOnlyList<(double Latitude, double Longitude)>> innerRings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(iso3166_2);
        ArgumentNullException.ThrowIfNull(outerRings);
        ArgumentNullException.ThrowIfNull(innerRings);
        if (outerRings.Count == 0 || outerRings.Any(ring => ring.Count < 4 || ring[0] != ring[^1]))
            throw new ArgumentException("At least one closed outer ring is required.", nameof(outerRings));
        if (innerRings.Any(ring => ring.Count < 4 || ring[0] != ring[^1]))
            throw new ArgumentException("All inner rings must be closed.", nameof(innerRings));

        Name = name;
        Iso3166_2 = iso3166_2;
        OuterRings = outerRings;
        InnerRings = innerRings;
    }

    public string Name { get; }
    public string Iso3166_2 { get; }
    public IReadOnlyList<IReadOnlyList<(double Latitude, double Longitude)>> OuterRings { get; }
    public IReadOnlyList<IReadOnlyList<(double Latitude, double Longitude)>> InnerRings { get; }

    public bool Contains(double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) ||
            latitude is < -90 or > 90 || longitude is < -180 or > 180)
            return false;

        var inOuter = OuterRings.Any(ring => IsInsideOrOnBoundary(ring, latitude, longitude));
        if (!inOuter)
            return false;

        return !InnerRings.Any(ring => IsInsideOrOnBoundary(ring, latitude, longitude));
    }

    private static bool IsInsideOrOnBoundary(
        IReadOnlyList<(double Latitude, double Longitude)> ring,
        double latitude,
        double longitude)
    {
        var inside = false;
        const double epsilon = 1e-10;
        for (var i = 0; i < ring.Count - 1; i++)
        {
            var a = ring[i];
            var b = ring[i + 1];
            var cross = (longitude - a.Longitude) * (b.Latitude - a.Latitude) -
                        (latitude - a.Latitude) * (b.Longitude - a.Longitude);
            if (Math.Abs(cross) <= epsilon &&
                longitude >= Math.Min(a.Longitude, b.Longitude) - epsilon &&
                longitude <= Math.Max(a.Longitude, b.Longitude) + epsilon &&
                latitude >= Math.Min(a.Latitude, b.Latitude) - epsilon &&
                latitude <= Math.Max(a.Latitude, b.Latitude) + epsilon)
                return true;

            var intersects = (a.Latitude > latitude) != (b.Latitude > latitude) &&
                longitude < (b.Longitude - a.Longitude) *
                (latitude - a.Latitude) / (b.Latitude - a.Latitude) + a.Longitude;
            if (intersects)
                inside = !inside;
        }
        return inside;
    }
}
