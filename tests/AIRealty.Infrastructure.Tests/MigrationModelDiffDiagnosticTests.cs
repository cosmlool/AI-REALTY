using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;
using Xunit.Abstractions;

namespace AIRealty.Infrastructure.Tests;

public sealed class MigrationModelDiffDiagnosticTests(ITestOutputHelper output)
{
    [Fact]
    public void PrintPendingModelDifferences()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite("Data Source=:memory:")
            .Options;
        using var db = new AppDbContext(options);
        var assembly = db.GetService<IMigrationsAssembly>();
        var differ = db.GetService<IMigrationsModelDiffer>();
        var source = assembly.ModelSnapshot!.Model.GetRelationalModel();
        var target = db.Model.GetRelationalModel();
        var differences = differ.GetDifferences(source, target);

        foreach (var operation in differences)
        {
            output.WriteLine(operation.GetType().Name);
            foreach (var property in operation.GetType().GetProperties()
                         .Where(x => x.CanRead && x.GetIndexParameters().Length == 0))
            {
                object? value;
                try { value = property.GetValue(operation); }
                catch { continue; }
                if (value is not null && property.Name != "Annotations")
                    output.WriteLine($"  {property.Name}: {value}");
            }
        }

        Assert.Empty(differences);
    }
}
