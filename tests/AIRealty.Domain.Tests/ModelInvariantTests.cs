using AIRealty.Domain.Entities;
using Xunit;

namespace AIRealty.Domain.Tests;

public sealed class ModelInvariantTests
{
    [Fact]
    public void PropertyLead_IsUnverifiedByDefault()
    {
        var lead = new PropertyLead();

        Assert.Equal("New", lead.DiscoveryStatus);
        Assert.Null(lead.PromotedPropertyId);
    }

    [Fact]
    public void OwnerLead_DoesNotAssumeOwnership()
    {
        var lead = new OwnerLead();

        Assert.Equal("Unknown", lead.ClaimedRole);
        Assert.Equal("Unverified", lead.VerificationStatus);
    }

    [Fact]
    public void ContactEvidence_IsUncheckedByDefault()
    {
        var evidence = new ContactEvidence();

        Assert.Null(evidence.PropertyContactId);
        Assert.Null(evidence.OwnerLeadId);
        Assert.Equal("Unchecked", evidence.VerificationStatus);
    }
}
