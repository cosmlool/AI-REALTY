using AIRealty.Application.Abstractions;
using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AIRealty.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, string connectionString)
    {
        services.AddDbContextFactory<AppDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());
        services.AddSingleton<ISourceExecutionLeaseManager, SqliteSourceExecutionLeaseManager>();
        services.AddHostedService<DatabaseMigrationHostedService>();
        return services;
    }
}
