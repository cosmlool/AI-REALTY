using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AIRealty.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261204170000_AddDealRequestOffers")]
public sealed class AddDealRequestOffers : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DealRequestOffers",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false).Annotation("Sqlite:Autoincrement", true),
                DealRequestId = table.Column<long>(type: "INTEGER", nullable: false),
                ListingId = table.Column<long>(type: "INTEGER", nullable: true),
                PropertyLeadId = table.Column<long>(type: "INTEGER", nullable: true),
                Status = table.Column<string>(type: "TEXT", nullable: false),
                SavedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                UpdatedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                ProposedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                ClosedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DealRequestOffers", x => x.Id);
                table.ForeignKey("FK_DealRequestOffers_DealRequests_DealRequestId", x => x.DealRequestId, "DealRequests", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_DealRequestOffers_Listings_ListingId", x => x.ListingId, "Listings", "Id", onDelete: ReferentialAction.Restrict);
                table.ForeignKey("FK_DealRequestOffers_PropertyLeads_PropertyLeadId", x => x.PropertyLeadId, "PropertyLeads", "Id", onDelete: ReferentialAction.Restrict);
                table.CheckConstraint("CK_DealRequestOffer_ExactlyOneRecord",
                    "(ListingId IS NOT NULL AND PropertyLeadId IS NULL) OR (ListingId IS NULL AND PropertyLeadId IS NOT NULL)");
            });

        migrationBuilder.CreateTable(
            name: "DealRequestOfferActivities",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false).Annotation("Sqlite:Autoincrement", true),
                DealRequestOfferId = table.Column<long>(type: "INTEGER", nullable: false),
                ActivityType = table.Column<string>(type: "TEXT", nullable: false),
                PreviousStatus = table.Column<string>(type: "TEXT", nullable: true),
                NewStatus = table.Column<string>(type: "TEXT", nullable: true),
                Note = table.Column<string>(type: "TEXT", nullable: true),
                OccurredUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DealRequestOfferActivities", x => x.Id);
                table.ForeignKey("FK_DealRequestOfferActivities_DealRequestOffers_DealRequestOfferId",
                    x => x.DealRequestOfferId, "DealRequestOffers", "Id", onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex("IX_DealRequestOffers_DealRequestId", "DealRequestOffers", "DealRequestId");
        migrationBuilder.CreateIndex("IX_DealRequestOffers_Status", "DealRequestOffers", "Status");
        migrationBuilder.CreateIndex("IX_DealRequestOffers_ListingId", "DealRequestOffers", "ListingId");
        migrationBuilder.CreateIndex("IX_DealRequestOffers_PropertyLeadId", "DealRequestOffers", "PropertyLeadId");
        migrationBuilder.CreateIndex("IX_DealRequestOffers_DealRequestId_ListingId",
            "DealRequestOffers", new[] { "DealRequestId", "ListingId" }, unique: true, filter: "ListingId IS NOT NULL");
        migrationBuilder.CreateIndex("IX_DealRequestOffers_DealRequestId_PropertyLeadId",
            "DealRequestOffers", new[] { "DealRequestId", "PropertyLeadId" }, unique: true, filter: "PropertyLeadId IS NOT NULL");
        migrationBuilder.CreateIndex("IX_DealRequestOfferActivities_DealRequestOfferId_OccurredUtc",
            "DealRequestOfferActivities", new[] { "DealRequestOfferId", "OccurredUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "DealRequestOfferActivities");
        migrationBuilder.DropTable(name: "DealRequestOffers");
    }
}
