namespace AIRealty.Application.Abstractions;

public interface ISourceExecutionLeaseManager
{
    Task<ISourceExecutionLease> AcquireAsync(long sourceId, CancellationToken cancellationToken);
}

public interface ISourceExecutionLease : IAsyncDisposable
{
    CancellationToken LostToken { get; }
}
