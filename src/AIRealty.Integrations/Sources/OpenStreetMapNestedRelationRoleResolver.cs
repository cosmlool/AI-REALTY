namespace AIRealty.Integrations.Sources;

/// <summary>Resolves outer/inner role inheritance through nested OSM boundary relations.</summary>
public static class OpenStreetMapNestedRelationRoleResolver
{
    public static bool TryResolve(string inheritedRole, string memberRole, out string effectiveRole)
    {
        var own = memberRole?.Trim().ToLowerInvariant() ?? string.Empty;
        var inherited = inheritedRole?.Trim().ToLowerInvariant() ?? string.Empty;
        effectiveRole = own is "outer" or "inner" ? own : inherited;
        return effectiveRole is "outer" or "inner";
    }
}
