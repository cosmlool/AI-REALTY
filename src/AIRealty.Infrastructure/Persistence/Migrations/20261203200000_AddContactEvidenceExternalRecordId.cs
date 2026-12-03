using Microsoft.EntityFrameworkCore.Migrations;

namespace AIRealty.Infrastructure.Persistence.Migrations;

public sealed partial class AddContactEvidenceExternalRecordId : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX IF EXISTS \"IX_ContactEvidence_SourceId\";");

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

        migrationBuilder.Sql(
            "CREATE INDEX IF NOT EXISTS \"IX_ContactEvidence_SourceId\" ON \"ContactEvidence\" (\"SourceId\");");
    }
}
