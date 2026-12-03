using AIRealty.Application.Abstractions;
using Microsoft.EntityFrameworkCore.Storage;

namespace AIRealty.Infrastructure.Persistence;

internal sealed class AppDbTransaction(IDbContextTransaction transaction) : IAppDbTransaction
{
    public Task CommitAsync(CancellationToken cancellationToken = default) =>
        transaction.CommitAsync(cancellationToken);

    public Task RollbackAsync(CancellationToken cancellationToken = default) =>
        transaction.RollbackAsync(cancellationToken);

    public ValueTask DisposeAsync() => transaction.DisposeAsync();
}
