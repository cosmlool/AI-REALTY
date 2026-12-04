using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AIRealty.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261204150000_AddIndependentDiscoveryCursors")]
public sealed class AddIndependentDiscoveryCursors : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PropertyDiscoveryCursor",
            table: "Sources",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OwnerDiscoveryCursor",
            table: "Sources",
            type: "TEXT",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(name: "PropertyDiscoveryCursor", table: "Sources");
        migrationBuilder.DropColumn(name: "OwnerDiscoveryCursor", table: "Sources");
    }
}
