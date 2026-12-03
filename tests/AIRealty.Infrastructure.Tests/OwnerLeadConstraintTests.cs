using AIRealty.Domain.Entities;
using AIRealty.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AIRealty.Infrastructure.Tests;

public sealed class OwnerLeadConstraintTests
{
    [Fact]
    public async Task OwnerLead_CannotReferenceBothPropertyAndPropertyLead()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options;

        await using var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();

        var contact = new Contact
        {
            DisplayName = "Тестовая организация",
            ContactType = "Company",
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        var property = new Property();
        var source = new Source
        {
            Code = "test-source",
            DisplayName = "Тестовый источник",
            AdapterKind = "Manual",
            SourceCategory = "Other",
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.AddRange(contact, property, source);
        await db.SaveChangesAsync();

        var propertyLead = new PropertyLead
        {
            SourceId = source.Id,
            FirstSeenUtc = DateTimeOffset.UtcNow,
            LastSeenUtc = DateTimeOffset.UtcNow,
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        };
        db.PropertyLeads.Add(propertyLead);
        await db.SaveChangesAsync();

        db.OwnerLeads.Add(new OwnerLead
        {
            ContactId = contact.Id,
            PropertyId = property.Id,
            PropertyLeadId = propertyLead.Id,
            ClaimedRole = "Unknown",
            VerificationStatus = "Unverified",
            CreatedUtc = DateTimeOffset.UtcNow,
            UpdatedUtc = DateTimeOffset.UtcNow
        });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
