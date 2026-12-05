using AIRealty.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace AIRealty.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Source> Sources { get; }
    DbSet<Listing> Listings { get; }
    DbSet<Property> Properties { get; }
    DbSet<PropertyLead> PropertyLeads { get; }
    DbSet<Contact> Contacts { get; }
    DbSet<OwnerLead> OwnerLeads { get; }
    DbSet<PropertyContact> PropertyContacts { get; }
    DbSet<ContactEvidence> ContactEvidence { get; }
    DbSet<ListingSnapshot> ListingSnapshots { get; }
    DbSet<DealRequest> DealRequests { get; }
    DbSet<DealRequestLocation> DealRequestLocations { get; }
    DbSet<ContactListing> ContactListings { get; }
    DbSet<AIAnalysis> AIAnalyses { get; }
    DbSet<CollectionRun> CollectionRuns { get; }
    DbSet<PropertyMatchCandidate> PropertyMatchCandidates { get; }
    DbSet<DealRequestOffer> DealRequestOffers { get; }
    DbSet<DealRequestOfferActivity> DealRequestOfferActivities { get; }
    DbSet<DesktopNotificationSettings> DesktopNotificationSettings { get; }
    DbSet<DesktopNotificationDelivery> DesktopNotificationDeliveries { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<IAppDbTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
    void ClearChangeTracker();
}
