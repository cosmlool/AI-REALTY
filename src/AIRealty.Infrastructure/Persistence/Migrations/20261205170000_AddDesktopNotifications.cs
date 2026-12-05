using AIRealty.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace AIRealty.Infrastructure.Persistence.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261205170000_AddDesktopNotifications")]
public sealed class AddDesktopNotifications : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DesktopNotificationSettings",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false),
                IsEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                ViewingRemindersEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                TaskDeadlinesEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                UpdatedUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesktopNotificationSettings", x => x.Id);
                table.CheckConstraint("CK_DesktopNotificationSettings_Singleton", "Id = 1");
            });

        migrationBuilder.CreateTable(
            name: "DesktopNotificationDeliveries",
            columns: table => new
            {
                Id = table.Column<long>(type: "INTEGER", nullable: false)
                    .Annotation("Sqlite:Autoincrement", true),
                DealRequestOfferId = table.Column<long>(type: "INTEGER", nullable: false),
                NotificationKey = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                NotificationType = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                ScheduledUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                DeliveredUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DesktopNotificationDeliveries", x => x.Id);
                table.ForeignKey(
                    name: "FK_DesktopNotificationDeliveries_DealRequestOffers_DealRequestOfferId",
                    column: x => x.DealRequestOfferId,
                    principalTable: "DealRequestOffers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DesktopNotificationDeliveries_NotificationKey",
            table: "DesktopNotificationDeliveries",
            column: "NotificationKey",
            unique: true);
        migrationBuilder.CreateIndex(
            name: "IX_DesktopNotificationDeliveries_DealRequestOfferId_DeliveredUtc",
            table: "DesktopNotificationDeliveries",
            columns: new[] { "DealRequestOfferId", "DeliveredUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "DesktopNotificationDeliveries");
        migrationBuilder.DropTable(name: "DesktopNotificationSettings");
    }
}
