using AIRealty.Application.Contracts;

namespace AIRealty.Application.Abstractions;

public interface ISourceAdapter : ISourceAdapterDescriptor
{
    Task<SourceFetchBatch> FetchAsync(SourceFetchRequest request, CancellationToken cancellationToken);
}
