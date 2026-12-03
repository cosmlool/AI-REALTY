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
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
