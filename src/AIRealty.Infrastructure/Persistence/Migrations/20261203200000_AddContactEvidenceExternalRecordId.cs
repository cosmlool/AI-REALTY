using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AIRealty.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261203200000_AddContactEvidenceExternalRecordId")]
public sealed partial class AddContactEvidenceExternalRecordId : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ContactEvidence_SourceId",
            table: "ContactEvidence");

        migrationBuilder.AddColumn<string>(
            name: "ExternalRecordId",
            table: "ContactEvidence",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_ContactEvidence_SourceId_ExternalRecordId",
            table: "ContactEvidence",
            columns: new[] { "SourceId", "ExternalRecordId" },
            unique: true,
            filter: "ExternalRecordId IS NOT NULL");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_ContactEvidence_SourceId_ExternalRecordId",
            table: "ContactEvidence");

        migrationBuilder.DropColumn(
            name: "ExternalRecordId",
            table: "ContactEvidence");

        migrationBuilder.CreateIndex(
            name: "IX_ContactEvidence_SourceId",
            table: "ContactEvidence",
            column: "SourceId");
    }
}
