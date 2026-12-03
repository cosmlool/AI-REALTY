using AIRealty.Application.Contracts;

namespace AIRealty.Application.Abstractions;

public interface ISourceAdapter
{
    string Key { get; }
    string DisplayName { get; }
    Task<SourceFetchBatch> FetchAsync(SourceFetchRequest request, CancellationToken cancellationToken);
}
