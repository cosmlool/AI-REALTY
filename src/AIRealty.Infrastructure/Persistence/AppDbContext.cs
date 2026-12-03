using AIRealty.Application.Abstractions;
using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options)
    : DbContext(options), IAppDbContext
{
    public DbSet<Source> Sources => Set<Source>();
    public DbSet<Listing> Listings => Set<Listing>();
    public DbSet<Property> Properties => Set<Property>();
    public DbSet<PropertyLead> PropertyLeads => Set<PropertyLead>();
    public DbSet<Contact> Contacts => Set<Contact>();
    public DbSet<OwnerLead> OwnerLeads => Set<OwnerLead>();
    public DbSet<PropertyContact> PropertyContacts => Set<PropertyContact>();
    public DbSet<ContactEvidence> ContactEvidence => Set<ContactEvidence>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Source>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.Code).HasMaxLength(100).IsRequired();
            b.Property(x => x.DisplayName).HasMaxLength(250).IsRequired();
            b.ToTable(t => t.HasCheckConstraint("CK_Source_PollInterval", "PollIntervalSeconds > 0"));
        });

        modelBuilder.Entity<Property>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.City, x.District });
            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Property_Latitude", "LatitudeE6 IS NULL OR LatitudeE6 BETWEEN -90000000 AND 90000000");
                t.HasCheckConstraint("CK_Property_Longitude", "LongitudeE6 IS NULL OR LongitudeE6 BETWEEN -180000000 AND 180000000");
                t.HasCheckConstraint("CK_Property_Area", "TotalAreaHundredthsSqm IS NULL OR TotalAreaHundredthsSqm >= 0");
            });
        });

        modelBuilder.Entity<Listing>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.SourceId, x.ExternalId }).IsUnique().HasFilter("ExternalId IS NOT NULL");
            b.HasIndex(x => x.PropertyId);
            b.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Property>().WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Listing_Price", "PriceMinor IS NULL OR PriceMinor >= 0");
                t.HasCheckConstraint("CK_Listing_Area", "AreaHundredthsSqm IS NULL OR AreaHundredthsSqm >= 0");
            });
        });

        modelBuilder.Entity<PropertyLead>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.SourceId, x.ExternalRecordId }).IsUnique().HasFilter("ExternalRecordId IS NOT NULL");
            b.HasIndex(x => new { x.DiscoveryStatus, x.LastSeenUtc });
            b.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Property>().WithMany().HasForeignKey(x => x.PromotedPropertyId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_PropertyLead_Confidence", "ConfidenceScore IS NULL OR ConfidenceScore BETWEEN 0 AND 1000");
                t.HasCheckConstraint("CK_PropertyLead_Area", "ApproxAreaHundredthsSqm IS NULL OR ApproxAreaHundredthsSqm >= 0");
            });
        });

        modelBuilder.Entity<Contact>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.DisplayName).HasMaxLength(300).IsRequired();
            b.HasIndex(x => x.NormalizedPhone);
            b.HasIndex(x => x.NormalizedEmail);
        });

        modelBuilder.Entity<OwnerLead>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasOne<Contact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Property>().WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PropertyLead>().WithMany().HasForeignKey(x => x.PropertyLeadId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_OwnerLead_OnePropertyRef", "NOT (PropertyId IS NOT NULL AND PropertyLeadId IS NOT NULL)");
                t.HasCheckConstraint("CK_OwnerLead_Confidence", "ConfidenceScore IS NULL OR ConfidenceScore BETWEEN 0 AND 1000");
            });
        });

        modelBuilder.Entity<PropertyContact>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasOne<Property>().WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Contact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
            b.HasIndex(x => new { x.PropertyId, x.ContactId, x.Role });
            b.ToTable(t => t.HasCheckConstraint("CK_PropertyContact_Confidence", "ConfidenceScore IS NULL OR ConfidenceScore BETWEEN 0 AND 1000"));
        });

        modelBuilder.Entity<ContactEvidence>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasOne<PropertyContact>().WithMany().HasForeignKey(x => x.PropertyContactId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<OwnerLead>().WithMany().HasForeignKey(x => x.OwnerLeadId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint(
                "CK_ContactEvidence_OneTarget",
                "(PropertyContactId IS NULL AND OwnerLeadId IS NOT NULL) OR (PropertyContactId IS NOT NULL AND OwnerLeadId IS NULL)"));
        });
    }
}
