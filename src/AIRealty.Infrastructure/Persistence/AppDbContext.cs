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
    public DbSet<ListingSnapshot> ListingSnapshots => Set<ListingSnapshot>();
    public DbSet<DealRequest> DealRequests => Set<DealRequest>();
    public DbSet<DealRequestLocation> DealRequestLocations => Set<DealRequestLocation>();
    public DbSet<ContactListing> ContactListings => Set<ContactListing>();
    public DbSet<AIAnalysis> AIAnalyses => Set<AIAnalysis>();
    public DbSet<CollectionRun> CollectionRuns => Set<CollectionRun>();
    public DbSet<PropertyMatchCandidate> PropertyMatchCandidates => Set<PropertyMatchCandidate>();
    public DbSet<DealRequestOffer> DealRequestOffers => Set<DealRequestOffer>();
    public DbSet<DealRequestOfferActivity> DealRequestOfferActivities => Set<DealRequestOfferActivity>();
    public DbSet<DesktopNotificationSettings> DesktopNotificationSettings => Set<DesktopNotificationSettings>();
    public DbSet<DesktopNotificationDelivery> DesktopNotificationDeliveries => Set<DesktopNotificationDelivery>();

    public async Task<IAppDbTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        var transaction = await Database.BeginTransactionAsync(cancellationToken);
        return new AppDbTransaction(transaction);
    }

    public void ClearChangeTracker() => ChangeTracker.Clear();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Source>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.Code).IsUnique();
            b.Property(x => x.Code).HasMaxLength(100).IsRequired();
            b.Property(x => x.DisplayName).HasMaxLength(250).IsRequired();
            b.Property(x => x.AdapterKind).HasMaxLength(40).IsRequired();
            b.Property(x => x.SourceCategory).HasMaxLength(60).IsRequired();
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
            b.HasIndex(x => new { x.SourceId, x.NormalizedUrl }).IsUnique().HasFilter("NormalizedUrl IS NOT NULL");
            b.HasIndex(x => new { x.SourceId, x.ListingStatus });
            b.HasIndex(x => x.PropertyId);
            b.HasIndex(x => new { x.DealType, x.PropertyType });
            b.HasIndex(x => x.PriceMinor);
            b.HasIndex(x => x.AreaHundredthsSqm);
            b.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Property>().WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Listing_Price", "PriceMinor IS NULL OR PriceMinor >= 0");
                t.HasCheckConstraint("CK_Listing_Area", "AreaHundredthsSqm IS NULL OR AreaHundredthsSqm >= 0");
                t.HasCheckConstraint("CK_Listing_Latitude", "LatitudeE6 IS NULL OR LatitudeE6 BETWEEN -90000000 AND 90000000");
                t.HasCheckConstraint("CK_Listing_Longitude", "LongitudeE6 IS NULL OR LongitudeE6 BETWEEN -180000000 AND 180000000");
            });
        });

        modelBuilder.Entity<PropertyLead>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.SourceId, x.ExternalRecordId }).IsUnique().HasFilter("ExternalRecordId IS NOT NULL");
            b.HasIndex(x => new { x.DiscoveryStatus, x.LastSeenUtc });
            b.HasIndex(x => new { x.City, x.District });
            b.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Property>().WithMany().HasForeignKey(x => x.PromotedPropertyId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t =>
            {
                t.HasCheckConstraint("CK_PropertyLead_Confidence", "ConfidenceScore IS NULL OR ConfidenceScore BETWEEN 0 AND 1000");
                t.HasCheckConstraint("CK_PropertyLead_Area", "ApproxAreaHundredthsSqm IS NULL OR ApproxAreaHundredthsSqm >= 0");
                t.HasCheckConstraint("CK_PropertyLead_Latitude", "LatitudeE6 IS NULL OR LatitudeE6 BETWEEN -90000000 AND 90000000");
                t.HasCheckConstraint("CK_PropertyLead_Longitude", "LongitudeE6 IS NULL OR LongitudeE6 BETWEEN -180000000 AND 180000000");
            });
        });

        modelBuilder.Entity<Contact>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.DisplayName).HasMaxLength(300).IsRequired();
            b.HasIndex(x => x.NormalizedPhone);
            b.HasIndex(x => x.NormalizedEmail);
            b.HasIndex(x => x.DisplayName);
        });

        modelBuilder.Entity<OwnerLead>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.LeadStatus);
            b.HasIndex(x => x.ContactId);
            b.HasIndex(x => x.PropertyId);
            b.HasIndex(x => x.PropertyLeadId);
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
            b.HasIndex(x => x.PropertyId);
            b.HasIndex(x => x.ContactId);
            b.HasIndex(x => x.VerificationStatus);
            b.HasOne<Property>().WithMany().HasForeignKey(x => x.PropertyId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Contact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint("CK_PropertyContact_Confidence", "ConfidenceScore IS NULL OR ConfidenceScore BETWEEN 0 AND 1000"));
        });

        modelBuilder.Entity<ContactEvidence>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.PropertyContactId);
            b.HasIndex(x => x.OwnerLeadId);
            b.HasIndex(x => new { x.SourceId, x.ExternalRecordId }).IsUnique().HasFilter("ExternalRecordId IS NOT NULL");
            b.HasOne<PropertyContact>().WithMany().HasForeignKey(x => x.PropertyContactId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<OwnerLead>().WithMany().HasForeignKey(x => x.OwnerLeadId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint(
                "CK_ContactEvidence_OneTarget",
                "(PropertyContactId IS NULL AND OwnerLeadId IS NOT NULL) OR (PropertyContactId IS NOT NULL AND OwnerLeadId IS NULL)"));
        });

        modelBuilder.Entity<CollectionRun>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.SourceId, x.StartedUtc });
            b.HasIndex(x => x.Status);
            b.HasOne<Source>().WithMany().HasForeignKey(x => x.SourceId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint(
                "CK_CollectionRun_Counters",
                "ItemsReceived >= 0 AND ItemsCreated >= 0 AND ItemsUpdated >= 0 AND ItemsUnchanged >= 0 AND ItemsRejected >= 0"));
        });

        modelBuilder.Entity<ListingSnapshot>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.ListingId, x.ObservedUtc });
            b.HasIndex(x => x.CollectionRunId);
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<CollectionRun>().WithMany().HasForeignKey(x => x.CollectionRunId).OnDelete(DeleteBehavior.SetNull);
            b.ToTable(t => t.HasCheckConstraint(
                "CK_ListingSnapshot_PriceArea",
                "(PriceMinor IS NULL OR PriceMinor >= 0) AND (AreaHundredthsSqm IS NULL OR AreaHundredthsSqm >= 0)"));
        });

        modelBuilder.Entity<DealRequest>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.ContactId);
            b.HasIndex(x => new { x.Status, x.Priority });
            b.HasOne<Contact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint(
                "CK_DealRequest_Ranges",
                "(BudgetMinMinor IS NULL OR BudgetMinMinor >= 0) AND (BudgetMaxMinor IS NULL OR BudgetMaxMinor >= 0) AND (BudgetMinMinor IS NULL OR BudgetMaxMinor IS NULL OR BudgetMinMinor <= BudgetMaxMinor) AND (AreaMinHundredthsSqm IS NULL OR AreaMinHundredthsSqm >= 0) AND (AreaMaxHundredthsSqm IS NULL OR AreaMaxHundredthsSqm >= 0) AND (AreaMinHundredthsSqm IS NULL OR AreaMaxHundredthsSqm IS NULL OR AreaMinHundredthsSqm <= AreaMaxHundredthsSqm)"));
        });

        modelBuilder.Entity<DealRequestLocation>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.DealRequestId);
            b.HasOne<DealRequest>().WithMany().HasForeignKey(x => x.DealRequestId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint(
                "CK_DealRequestLocation_Radius",
                "RadiusMeters IS NULL OR RadiusMeters >= 0"));
        });

        modelBuilder.Entity<ContactListing>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.ContactId);
            b.HasIndex(x => x.ListingId);
            b.HasIndex(x => x.DealRequestId);
            b.HasOne<Contact>().WithMany().HasForeignKey(x => x.ContactId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<DealRequest>().WithMany().HasForeignKey(x => x.DealRequestId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AIAnalysis>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.ListingId, x.RequestedUtc });
            b.HasIndex(x => x.Status);
            b.Property(x => x.ProviderKey).HasMaxLength(100).IsRequired();
            b.Property(x => x.PromptVersion).HasMaxLength(100).IsRequired();
            b.Property(x => x.OutputSchemaVersion).HasMaxLength(100).IsRequired();
            b.Property(x => x.InputHash).HasMaxLength(128).IsRequired();
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint(
                "CK_AIAnalysis_NonNegativeUsage",
                "(TokensInput IS NULL OR TokensInput >= 0) AND (TokensOutput IS NULL OR TokensOutput >= 0) AND (CostMinor IS NULL OR CostMinor >= 0)"));
        });

        modelBuilder.Entity<PropertyMatchCandidate>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.ListingIdA, x.ListingIdB }).IsUnique();
            b.HasIndex(x => x.Status);
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingIdA).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingIdB).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint(
                "CK_PropertyMatchCandidate_OrderAndScore",
                "ListingIdA < ListingIdB AND (MatchScore IS NULL OR MatchScore BETWEEN 0 AND 1000)"));
        });

        modelBuilder.Entity<DealRequestOffer>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => x.DealRequestId);
            b.HasIndex(x => x.Status);
            b.HasIndex(x => x.ReminderUtc);
            b.HasIndex(x => x.NextActionDueUtc);
            b.HasIndex(x => x.ListingId);
            b.HasIndex(x => x.PropertyLeadId);
            b.HasIndex(x => new { x.DealRequestId, x.ListingId }).IsUnique().HasFilter("ListingId IS NOT NULL");
            b.HasIndex(x => new { x.DealRequestId, x.PropertyLeadId }).IsUnique().HasFilter("PropertyLeadId IS NOT NULL");
            b.HasOne<DealRequest>().WithMany().HasForeignKey(x => x.DealRequestId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
            b.HasOne<PropertyLead>().WithMany().HasForeignKey(x => x.PropertyLeadId).OnDelete(DeleteBehavior.Restrict);
            b.ToTable(t => t.HasCheckConstraint(
                "CK_DealRequestOffer_ExactlyOneRecord",
                "(ListingId IS NOT NULL AND PropertyLeadId IS NULL) OR (ListingId IS NULL AND PropertyLeadId IS NOT NULL)"));
        });

        modelBuilder.Entity<DesktopNotificationSettings>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.Id).ValueGeneratedNever();
            b.ToTable(t => t.HasCheckConstraint("CK_DesktopNotificationSettings_Singleton", "Id = 1"));
        });

        modelBuilder.Entity<DesktopNotificationDelivery>(b =>
        {
            b.HasKey(x => x.Id);
            b.Property(x => x.NotificationKey).HasMaxLength(200).IsRequired();
            b.Property(x => x.NotificationType).HasMaxLength(40).IsRequired();
            b.HasIndex(x => x.NotificationKey).IsUnique();
            b.HasIndex(x => new { x.DealRequestOfferId, x.DeliveredUtc });
            b.HasOne<DealRequestOffer>().WithMany().HasForeignKey(x => x.DealRequestOfferId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DealRequestOfferActivity>(b =>
        {
            b.HasKey(x => x.Id);
            b.HasIndex(x => new { x.DealRequestOfferId, x.OccurredUtc });
            b.HasOne<DealRequestOffer>().WithMany().HasForeignKey(x => x.DealRequestOfferId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
