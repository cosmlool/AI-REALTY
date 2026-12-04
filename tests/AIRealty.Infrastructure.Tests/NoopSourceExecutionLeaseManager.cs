using AIRealty.Application.Abstractions;

namespace AIRealty.Infrastructure.Tests;

internal sealed class NoopSourceExecutionLeaseManager : ISourceExecutionLeaseManager
{
    public static NoopSourceExecutionLeaseManager Instance { get; } = new();

    public Task<ISourceExecutionLease> AcquireAsync(long sourceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<ISourceExecutionLease>(new Lease());
    }

    private sealed class Lease : ISourceExecutionLease
    {
        public CancellationToken LostToken => CancellationToken.None;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
