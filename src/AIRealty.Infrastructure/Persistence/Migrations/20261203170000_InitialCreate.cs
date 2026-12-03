using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AIRealty.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203170000_InitialCreate")]
public sealed class InitialCreate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE TABLE "Properties" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Properties" PRIMARY KEY AUTOINCREMENT,
                "DisplayName" TEXT NULL, "PropertyType" TEXT NULL, "AddressText" TEXT NULL,
                "Region" TEXT NULL, "City" TEXT NULL, "District" TEXT NULL,
                "LatitudeE6" INTEGER NULL, "LongitudeE6" INTEGER NULL,
                "TotalAreaHundredthsSqm" INTEGER NULL, "Notes" TEXT NULL,
                "CreatedUtc" TEXT NOT NULL, "UpdatedUtc" TEXT NOT NULL,
                "IsArchived" INTEGER NOT NULL,
                CONSTRAINT "CK_Property_Latitude" CHECK (LatitudeE6 IS NULL OR LatitudeE6 BETWEEN -90000000 AND 90000000),
                CONSTRAINT "CK_Property_Longitude" CHECK (LongitudeE6 IS NULL OR LongitudeE6 BETWEEN -180000000 AND 180000000),
                CONSTRAINT "CK_Property_Area" CHECK (TotalAreaHundredthsSqm IS NULL OR TotalAreaHundredthsSqm >= 0)
            );

            CREATE TABLE "Sources" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Sources" PRIMARY KEY AUTOINCREMENT,
                "Code" TEXT NOT NULL, "DisplayName" TEXT NOT NULL, "AdapterKind" TEXT NOT NULL,
                "SourceCategory" TEXT NOT NULL, "IsEnabled" INTEGER NOT NULL,
                "PollIntervalSeconds" INTEGER NOT NULL, "ConfigurationJson" TEXT NULL, "Cursor" TEXT NULL,
                "LastAttemptUtc" TEXT NULL, "LastSuccessUtc" TEXT NULL,
                "CreatedUtc" TEXT NOT NULL, "UpdatedUtc" TEXT NOT NULL,
                CONSTRAINT "CK_Source_PollInterval" CHECK (PollIntervalSeconds > 0)
            );

            CREATE TABLE "Contacts" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Contacts" PRIMARY KEY AUTOINCREMENT,
                "DisplayName" TEXT NOT NULL, "CompanyName" TEXT NULL, "Phone" TEXT NULL,
                "NormalizedPhone" TEXT NULL, "Email" TEXT NULL, "NormalizedEmail" TEXT NULL,
                "ContactType" TEXT NOT NULL, "Notes" TEXT NULL,
                "CreatedUtc" TEXT NOT NULL, "UpdatedUtc" TEXT NOT NULL, "IsArchived" INTEGER NOT NULL
            );

            CREATE TABLE "Listings" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_Listings" PRIMARY KEY AUTOINCREMENT,
                "SourceId" INTEGER NOT NULL, "PropertyId" INTEGER NULL, "ExternalId" TEXT NULL,
                "SourceUrl" TEXT NULL, "NormalizedUrl" TEXT NULL, "Title" TEXT NULL, "Description" TEXT NULL,
                "DealType" TEXT NULL, "PropertyType" TEXT NULL, "ListingStatus" TEXT NOT NULL,
                "PriceMinor" INTEGER NULL, "CurrencyCode" TEXT NULL, "PricePeriod" TEXT NULL,
                "AreaHundredthsSqm" INTEGER NULL, "Floor" TEXT NULL, "FloorsTotal" INTEGER NULL,
                "AddressText" TEXT NULL, "Region" TEXT NULL, "City" TEXT NULL, "District" TEXT NULL,
                "LatitudeE6" INTEGER NULL, "LongitudeE6" INTEGER NULL,
                "PublishedUtc" TEXT NULL, "SourceUpdatedUtc" TEXT NULL,
                "FirstSeenUtc" TEXT NOT NULL, "LastSeenUtc" TEXT NOT NULL,
                "RawPayloadJson" TEXT NULL, "ContentHash" TEXT NULL,
                "CreatedUtc" TEXT NOT NULL, "UpdatedUtc" TEXT NOT NULL, "IsArchived" INTEGER NOT NULL,
                CONSTRAINT "FK_Listings_Sources_SourceId" FOREIGN KEY ("SourceId") REFERENCES "Sources" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_Listings_Properties_PropertyId" FOREIGN KEY ("PropertyId") REFERENCES "Properties" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_Listing_Price" CHECK (PriceMinor IS NULL OR PriceMinor >= 0),
                CONSTRAINT "CK_Listing_Area" CHECK (AreaHundredthsSqm IS NULL OR AreaHundredthsSqm >= 0),
                CONSTRAINT "CK_Listing_Latitude" CHECK (LatitudeE6 IS NULL OR LatitudeE6 BETWEEN -90000000 AND 90000000),
                CONSTRAINT "CK_Listing_Longitude" CHECK (LongitudeE6 IS NULL OR LongitudeE6 BETWEEN -180000000 AND 180000000)
            );

            CREATE TABLE "PropertyLeads" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_PropertyLeads" PRIMARY KEY AUTOINCREMENT,
                "SourceId" INTEGER NOT NULL, "ExternalRecordId" TEXT NULL, "SourceUrl" TEXT NULL,
                "DisplayName" TEXT NULL, "PropertyType" TEXT NULL, "AddressText" TEXT NULL,
                "Region" TEXT NULL, "City" TEXT NULL, "District" TEXT NULL,
                "LatitudeE6" INTEGER NULL, "LongitudeE6" INTEGER NULL, "ApproxAreaHundredthsSqm" INTEGER NULL,
                "DiscoveryStatus" TEXT NOT NULL, "ConfidenceScore" INTEGER NULL,
                "RawPayloadJson" TEXT NULL, "ContentHash" TEXT NULL, "PromotedPropertyId" INTEGER NULL,
                "FirstSeenUtc" TEXT NOT NULL, "LastSeenUtc" TEXT NOT NULL,
                "CreatedUtc" TEXT NOT NULL, "UpdatedUtc" TEXT NOT NULL,
                CONSTRAINT "FK_PropertyLeads_Sources_SourceId" FOREIGN KEY ("SourceId") REFERENCES "Sources" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PropertyLeads_Properties_PromotedPropertyId" FOREIGN KEY ("PromotedPropertyId") REFERENCES "Properties" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_PropertyLead_Confidence" CHECK (ConfidenceScore IS NULL OR ConfidenceScore BETWEEN 0 AND 1000),
                CONSTRAINT "CK_PropertyLead_Area" CHECK (ApproxAreaHundredthsSqm IS NULL OR ApproxAreaHundredthsSqm >= 0),
                CONSTRAINT "CK_PropertyLead_Latitude" CHECK (LatitudeE6 IS NULL OR LatitudeE6 BETWEEN -90000000 AND 90000000),
                CONSTRAINT "CK_PropertyLead_Longitude" CHECK (LongitudeE6 IS NULL OR LongitudeE6 BETWEEN -180000000 AND 180000000)
            );

            CREATE TABLE "CollectionRuns" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_CollectionRuns" PRIMARY KEY AUTOINCREMENT,
                "SourceId" INTEGER NOT NULL, "StartedUtc" TEXT NOT NULL, "CompletedUtc" TEXT NULL,
                "Status" TEXT NOT NULL, "ItemsReceived" INTEGER NOT NULL, "ItemsCreated" INTEGER NOT NULL,
                "ItemsUpdated" INTEGER NOT NULL, "ItemsUnchanged" INTEGER NOT NULL, "ItemsRejected" INTEGER NOT NULL,
                "ErrorSummary" TEXT NULL, "ContinuationCursor" TEXT NULL,
                CONSTRAINT "FK_CollectionRuns_Sources_SourceId" FOREIGN KEY ("SourceId") REFERENCES "Sources" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_CollectionRun_Counters" CHECK (ItemsReceived >= 0 AND ItemsCreated >= 0 AND ItemsUpdated >= 0 AND ItemsUnchanged >= 0 AND ItemsRejected >= 0)
            );

            CREATE TABLE "OwnerLeads" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_OwnerLeads" PRIMARY KEY AUTOINCREMENT,
                "ContactId" INTEGER NOT NULL, "PropertyId" INTEGER NULL, "PropertyLeadId" INTEGER NULL,
                "LeadStatus" TEXT NOT NULL, "ClaimedRole" TEXT NOT NULL, "VerificationStatus" TEXT NOT NULL,
                "ConfidenceScore" INTEGER NULL, "Notes" TEXT NULL, "CreatedUtc" TEXT NOT NULL, "UpdatedUtc" TEXT NOT NULL,
                CONSTRAINT "FK_OwnerLeads_Contacts_ContactId" FOREIGN KEY ("ContactId") REFERENCES "Contacts" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_OwnerLeads_Properties_PropertyId" FOREIGN KEY ("PropertyId") REFERENCES "Properties" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_OwnerLeads_PropertyLeads_PropertyLeadId" FOREIGN KEY ("PropertyLeadId") REFERENCES "PropertyLeads" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_OwnerLead_OnePropertyRef" CHECK (NOT (PropertyId IS NOT NULL AND PropertyLeadId IS NOT NULL)),
                CONSTRAINT "CK_OwnerLead_Confidence" CHECK (ConfidenceScore IS NULL OR ConfidenceScore BETWEEN 0 AND 1000)
            );

            CREATE TABLE "PropertyContacts" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_PropertyContacts" PRIMARY KEY AUTOINCREMENT,
                "PropertyId" INTEGER NOT NULL, "ContactId" INTEGER NOT NULL, "Role" TEXT NOT NULL,
                "VerificationStatus" TEXT NOT NULL, "ConfidenceScore" INTEGER NULL, "IsPrimary" INTEGER NOT NULL,
                "Notes" TEXT NULL, "CreatedUtc" TEXT NOT NULL, "UpdatedUtc" TEXT NOT NULL,
                CONSTRAINT "FK_PropertyContacts_Properties_PropertyId" FOREIGN KEY ("PropertyId") REFERENCES "Properties" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PropertyContacts_Contacts_ContactId" FOREIGN KEY ("ContactId") REFERENCES "Contacts" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_PropertyContact_Confidence" CHECK (ConfidenceScore IS NULL OR ConfidenceScore BETWEEN 0 AND 1000)
            );

            CREATE TABLE "ContactEvidence" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_ContactEvidence" PRIMARY KEY AUTOINCREMENT,
                "PropertyContactId" INTEGER NULL, "OwnerLeadId" INTEGER NULL, "SourceId" INTEGER NULL,
                "EvidenceType" TEXT NOT NULL, "EvidenceUrl" TEXT NULL, "EvidenceTitle" TEXT NULL,
                "EvidenceExcerpt" TEXT NULL, "CapturedUtc" TEXT NOT NULL, "CheckedUtc" TEXT NULL,
                "VerificationStatus" TEXT NOT NULL, "Notes" TEXT NULL,
                CONSTRAINT "FK_ContactEvidence_PropertyContacts_PropertyContactId" FOREIGN KEY ("PropertyContactId") REFERENCES "PropertyContacts" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_ContactEvidence_OwnerLeads_OwnerLeadId" FOREIGN KEY ("OwnerLeadId") REFERENCES "OwnerLeads" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_ContactEvidence_Sources_SourceId" FOREIGN KEY ("SourceId") REFERENCES "Sources" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_ContactEvidence_OneTarget" CHECK ((PropertyContactId IS NULL AND OwnerLeadId IS NOT NULL) OR (PropertyContactId IS NOT NULL AND OwnerLeadId IS NULL))
            );

            CREATE TABLE "ListingSnapshots" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_ListingSnapshots" PRIMARY KEY AUTOINCREMENT,
                "ListingId" INTEGER NOT NULL, "CollectionRunId" INTEGER NULL, "ObservedUtc" TEXT NOT NULL,
                "ListingStatus" TEXT NOT NULL, "PriceMinor" INTEGER NULL, "CurrencyCode" TEXT NULL,
                "PricePeriod" TEXT NULL, "AreaHundredthsSqm" INTEGER NULL, "Title" TEXT NULL,
                "Description" TEXT NULL, "AddressText" TEXT NULL, "ContentHash" TEXT NULL, "SnapshotJson" TEXT NULL,
                CONSTRAINT "FK_ListingSnapshots_Listings_ListingId" FOREIGN KEY ("ListingId") REFERENCES "Listings" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_ListingSnapshots_CollectionRuns_CollectionRunId" FOREIGN KEY ("CollectionRunId") REFERENCES "CollectionRuns" ("Id") ON DELETE SET NULL,
                CONSTRAINT "CK_ListingSnapshot_PriceArea" CHECK ((PriceMinor IS NULL OR PriceMinor >= 0) AND (AreaHundredthsSqm IS NULL OR AreaHundredthsSqm >= 0))
            );

            CREATE TABLE "DealRequests" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_DealRequests" PRIMARY KEY AUTOINCREMENT,
                "ContactId" INTEGER NOT NULL, "Title" TEXT NOT NULL, "DealType" TEXT NOT NULL,
                "PropertyType" TEXT NULL, "BudgetMinMinor" INTEGER NULL, "BudgetMaxMinor" INTEGER NULL,
                "CurrencyCode" TEXT NULL, "PricePeriod" TEXT NULL, "AreaMinHundredthsSqm" INTEGER NULL,
                "AreaMaxHundredthsSqm" INTEGER NULL, "RequirementsText" TEXT NULL, "Status" TEXT NOT NULL,
                "Priority" TEXT NOT NULL, "CreatedUtc" TEXT NOT NULL, "UpdatedUtc" TEXT NOT NULL, "IsArchived" INTEGER NOT NULL,
                CONSTRAINT "FK_DealRequests_Contacts_ContactId" FOREIGN KEY ("ContactId") REFERENCES "Contacts" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_DealRequest_Ranges" CHECK (
                    (BudgetMinMinor IS NULL OR BudgetMinMinor >= 0) AND (BudgetMaxMinor IS NULL OR BudgetMaxMinor >= 0) AND
                    (BudgetMinMinor IS NULL OR BudgetMaxMinor IS NULL OR BudgetMinMinor <= BudgetMaxMinor) AND
                    (AreaMinHundredthsSqm IS NULL OR AreaMinHundredthsSqm >= 0) AND (AreaMaxHundredthsSqm IS NULL OR AreaMaxHundredthsSqm >= 0) AND
                    (AreaMinHundredthsSqm IS NULL OR AreaMaxHundredthsSqm IS NULL OR AreaMinHundredthsSqm <= AreaMaxHundredthsSqm)
                )
            );

            CREATE TABLE "DealRequestLocations" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_DealRequestLocations" PRIMARY KEY AUTOINCREMENT,
                "DealRequestId" INTEGER NOT NULL, "MatchMode" TEXT NOT NULL, "Region" TEXT NULL,
                "City" TEXT NULL, "District" TEXT NULL, "Locality" TEXT NULL, "AddressText" TEXT NULL,
                "CenterLatitudeE6" INTEGER NULL, "CenterLongitudeE6" INTEGER NULL, "RadiusMeters" INTEGER NULL,
                "CreatedUtc" TEXT NOT NULL,
                CONSTRAINT "FK_DealRequestLocations_DealRequests_DealRequestId" FOREIGN KEY ("DealRequestId") REFERENCES "DealRequests" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_DealRequestLocation_Radius" CHECK (RadiusMeters IS NULL OR RadiusMeters >= 0)
            );

            CREATE TABLE "ContactListings" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_ContactListings" PRIMARY KEY AUTOINCREMENT,
                "ContactId" INTEGER NOT NULL, "ListingId" INTEGER NOT NULL, "DealRequestId" INTEGER NULL,
                "RelationshipType" TEXT NOT NULL, "Status" TEXT NOT NULL, "Notes" TEXT NULL,
                "CreatedUtc" TEXT NOT NULL, "UpdatedUtc" TEXT NOT NULL,
                CONSTRAINT "FK_ContactListings_Contacts_ContactId" FOREIGN KEY ("ContactId") REFERENCES "Contacts" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_ContactListings_Listings_ListingId" FOREIGN KEY ("ListingId") REFERENCES "Listings" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_ContactListings_DealRequests_DealRequestId" FOREIGN KEY ("DealRequestId") REFERENCES "DealRequests" ("Id") ON DELETE RESTRICT
            );

            CREATE TABLE "AIAnalyses" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_AIAnalyses" PRIMARY KEY AUTOINCREMENT,
                "ListingId" INTEGER NOT NULL, "ProviderKey" TEXT NOT NULL, "ModelKey" TEXT NULL,
                "PromptVersion" TEXT NOT NULL, "OutputSchemaVersion" TEXT NOT NULL, "Status" TEXT NOT NULL,
                "InputHash" TEXT NOT NULL, "Summary" TEXT NULL, "ResultJson" TEXT NULL,
                "ErrorCode" TEXT NULL, "ErrorMessage" TEXT NULL, "TokensInput" INTEGER NULL,
                "TokensOutput" INTEGER NULL, "CostMinor" INTEGER NULL, "CostCurrencyCode" TEXT NULL,
                "RequestedUtc" TEXT NOT NULL, "CompletedUtc" TEXT NULL,
                CONSTRAINT "FK_AIAnalyses_Listings_ListingId" FOREIGN KEY ("ListingId") REFERENCES "Listings" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_AIAnalysis_NonNegativeUsage" CHECK ((TokensInput IS NULL OR TokensInput >= 0) AND (TokensOutput IS NULL OR TokensOutput >= 0) AND (CostMinor IS NULL OR CostMinor >= 0))
            );

            CREATE TABLE "PropertyMatchCandidates" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_PropertyMatchCandidates" PRIMARY KEY AUTOINCREMENT,
                "ListingIdA" INTEGER NOT NULL, "ListingIdB" INTEGER NOT NULL, "MatchScore" INTEGER NULL,
                "MatchReasonsJson" TEXT NULL, "Status" TEXT NOT NULL, "ReviewedUtc" TEXT NULL, "CreatedUtc" TEXT NOT NULL,
                CONSTRAINT "FK_PropertyMatchCandidates_Listings_ListingIdA" FOREIGN KEY ("ListingIdA") REFERENCES "Listings" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "FK_PropertyMatchCandidates_Listings_ListingIdB" FOREIGN KEY ("ListingIdB") REFERENCES "Listings" ("Id") ON DELETE RESTRICT,
                CONSTRAINT "CK_PropertyMatchCandidate_OrderAndScore" CHECK (ListingIdA < ListingIdB AND (MatchScore IS NULL OR MatchScore BETWEEN 0 AND 1000))
            );

            CREATE UNIQUE INDEX "IX_Sources_Code" ON "Sources" ("Code");
            CREATE INDEX "IX_Properties_City_District" ON "Properties" ("City", "District");
            CREATE UNIQUE INDEX "IX_Listings_SourceId_ExternalId" ON "Listings" ("SourceId", "ExternalId") WHERE ExternalId IS NOT NULL;
            CREATE UNIQUE INDEX "IX_Listings_SourceId_NormalizedUrl" ON "Listings" ("SourceId", "NormalizedUrl") WHERE NormalizedUrl IS NOT NULL;
            CREATE INDEX "IX_Listings_SourceId_ListingStatus" ON "Listings" ("SourceId", "ListingStatus");
            CREATE INDEX "IX_Listings_PropertyId" ON "Listings" ("PropertyId");
            CREATE INDEX "IX_Listings_DealType_PropertyType" ON "Listings" ("DealType", "PropertyType");
            CREATE INDEX "IX_Listings_PriceMinor" ON "Listings" ("PriceMinor");
            CREATE INDEX "IX_Listings_AreaHundredthsSqm" ON "Listings" ("AreaHundredthsSqm");
            CREATE UNIQUE INDEX "IX_PropertyLeads_SourceId_ExternalRecordId" ON "PropertyLeads" ("SourceId", "ExternalRecordId") WHERE ExternalRecordId IS NOT NULL;
            CREATE INDEX "IX_PropertyLeads_DiscoveryStatus_LastSeenUtc" ON "PropertyLeads" ("DiscoveryStatus", "LastSeenUtc");
            CREATE INDEX "IX_PropertyLeads_City_District" ON "PropertyLeads" ("City", "District");
            CREATE INDEX "IX_Contacts_NormalizedPhone" ON "Contacts" ("NormalizedPhone");
            CREATE INDEX "IX_Contacts_NormalizedEmail" ON "Contacts" ("NormalizedEmail");
            CREATE INDEX "IX_Contacts_DisplayName" ON "Contacts" ("DisplayName");
            CREATE INDEX "IX_CollectionRuns_SourceId_StartedUtc" ON "CollectionRuns" ("SourceId", "StartedUtc");
            CREATE INDEX "IX_CollectionRuns_Status" ON "CollectionRuns" ("Status");
            CREATE INDEX "IX_OwnerLeads_LeadStatus" ON "OwnerLeads" ("LeadStatus");
            CREATE INDEX "IX_OwnerLeads_ContactId" ON "OwnerLeads" ("ContactId");
            CREATE INDEX "IX_OwnerLeads_PropertyId" ON "OwnerLeads" ("PropertyId");
            CREATE INDEX "IX_OwnerLeads_PropertyLeadId" ON "OwnerLeads" ("PropertyLeadId");
            CREATE INDEX "IX_PropertyContacts_PropertyId" ON "PropertyContacts" ("PropertyId");
            CREATE INDEX "IX_PropertyContacts_ContactId" ON "PropertyContacts" ("ContactId");
            CREATE INDEX "IX_PropertyContacts_VerificationStatus" ON "PropertyContacts" ("VerificationStatus");
            CREATE INDEX "IX_ContactEvidence_PropertyContactId" ON "ContactEvidence" ("PropertyContactId");
            CREATE INDEX "IX_ContactEvidence_OwnerLeadId" ON "ContactEvidence" ("OwnerLeadId");
            CREATE INDEX "IX_ListingSnapshots_ListingId_ObservedUtc" ON "ListingSnapshots" ("ListingId", "ObservedUtc");
            CREATE INDEX "IX_ListingSnapshots_CollectionRunId" ON "ListingSnapshots" ("CollectionRunId");
            CREATE INDEX "IX_DealRequests_ContactId" ON "DealRequests" ("ContactId");
            CREATE INDEX "IX_DealRequests_Status_Priority" ON "DealRequests" ("Status", "Priority");
            CREATE INDEX "IX_DealRequestLocations_DealRequestId" ON "DealRequestLocations" ("DealRequestId");
            CREATE INDEX "IX_ContactListings_ContactId" ON "ContactListings" ("ContactId");
            CREATE INDEX "IX_ContactListings_ListingId" ON "ContactListings" ("ListingId");
            CREATE INDEX "IX_ContactListings_DealRequestId" ON "ContactListings" ("DealRequestId");
            CREATE INDEX "IX_AIAnalyses_ListingId_RequestedUtc" ON "AIAnalyses" ("ListingId", "RequestedUtc");
            CREATE INDEX "IX_AIAnalyses_Status" ON "AIAnalyses" ("Status");
            CREATE UNIQUE INDEX "IX_PropertyMatchCandidates_ListingIdA_ListingIdB" ON "PropertyMatchCandidates" ("ListingIdA", "ListingIdB");
            CREATE INDEX "IX_PropertyMatchCandidates_Status" ON "PropertyMatchCandidates" ("Status");
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            DROP TABLE IF EXISTS "PropertyMatchCandidates";
            DROP TABLE IF EXISTS "AIAnalyses";
            DROP TABLE IF EXISTS "ContactListings";
            DROP TABLE IF EXISTS "DealRequestLocations";
            DROP TABLE IF EXISTS "DealRequests";
            DROP TABLE IF EXISTS "ListingSnapshots";
            DROP TABLE IF EXISTS "ContactEvidence";
            DROP TABLE IF EXISTS "PropertyContacts";
            DROP TABLE IF EXISTS "OwnerLeads";
            DROP TABLE IF EXISTS "CollectionRuns";
            DROP TABLE IF EXISTS "PropertyLeads";
            DROP TABLE IF EXISTS "Listings";
            DROP TABLE IF EXISTS "Contacts";
            DROP TABLE IF EXISTS "Sources";
            DROP TABLE IF EXISTS "Properties";
            """);
    }
}
