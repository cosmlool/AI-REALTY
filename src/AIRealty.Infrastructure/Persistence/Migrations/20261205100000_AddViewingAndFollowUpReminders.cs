using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AIRealty.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261205100000_AddViewingAndFollowUpReminders")]
public sealed class AddViewingAndFollowUpReminders : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ViewingUtc", table: "DealRequestOffers", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "ViewingAddress", table: "DealRequestOffers", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "ReminderUtc", table: "DealRequestOffers", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>(
            name: "NextActionText", table: "DealRequestOffers", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "NextActionDueUtc", table: "DealRequestOffers", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "NextActionCompletedUtc", table: "DealRequestOffers", type: "TEXT", nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_DealRequestOffers_ReminderUtc", table: "DealRequestOffers", column: "ReminderUtc");
        migrationBuilder.CreateIndex(
            name: "IX_DealRequestOffers_NextActionDueUtc", table: "DealRequestOffers", column: "NextActionDueUtc");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(name: "IX_DealRequestOffers_ReminderUtc", table: "DealRequestOffers");
        migrationBuilder.DropIndex(name: "IX_DealRequestOffers_NextActionDueUtc", table: "DealRequestOffers");
        migrationBuilder.DropColumn(name: "ViewingUtc", table: "DealRequestOffers");
        migrationBuilder.DropColumn(name: "ViewingAddress", table: "DealRequestOffers");
        migrationBuilder.DropColumn(name: "ReminderUtc", table: "DealRequestOffers");
        migrationBuilder.DropColumn(name: "NextActionText", table: "DealRequestOffers");
        migrationBuilder.DropColumn(name: "NextActionDueUtc", table: "DealRequestOffers");
        migrationBuilder.DropColumn(name: "NextActionCompletedUtc", table: "DealRequestOffers");
    }
}
