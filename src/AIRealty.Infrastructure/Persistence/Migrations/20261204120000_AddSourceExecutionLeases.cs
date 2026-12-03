using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AIRealty.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261204120000_AddSourceExecutionLeases")]
public sealed class AddSourceExecutionLeases : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("""
CREATE TABLE SourceExecutionLeases (
    SourceId INTEGER NOT NULL PRIMARY KEY,
    OwnerToken TEXT NOT NULL,
    ExpiresUtc TEXT NOT NULL,
    CONSTRAINT FK_SourceExecutionLeases_Sources_SourceId
        FOREIGN KEY (SourceId) REFERENCES Sources (Id) ON DELETE CASCADE
);
CREATE INDEX IX_SourceExecutionLeases_ExpiresUtc ON SourceExecutionLeases (ExpiresUtc);
""");

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.Sql("DROP TABLE IF EXISTS SourceExecutionLeases;");
}
