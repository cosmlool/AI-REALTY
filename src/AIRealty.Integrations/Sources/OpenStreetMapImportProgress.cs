namespace AIRealty.Integrations.Sources;

/// <summary>Observable progress for the user-triggered OpenStreetMap import.</summary>
public sealed record OpenStreetMapImportProgress(
    string Phase,
    string Message,
    long? Completed = null,
    long? Total = null,
    string? Unit = null);
