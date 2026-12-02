using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookly.Infrastructure.Data.Migrations;

/// <inheritdoc />
public partial class _20261202221912_StaffColorsAndIdempotency : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Color",
            table: "Staff",
            type: "TEXT",
            maxLength: 7,
            nullable: false,
            defaultValue: "#1F8FE5");

        migrationBuilder.AddColumn<string>(
            name: "IdempotencyKey",
            table: "Bookings",
            type: "TEXT",
            maxLength: 64,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Bookings_BusinessId_IdempotencyKey",
            table: "Bookings",
            columns: new[] { "BusinessId", "IdempotencyKey" },
            unique: true,
            filter: "\"IdempotencyKey\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Bookings_BusinessId_IdempotencyKey",
            table: "Bookings");

        migrationBuilder.DropColumn(
            name: "Color",
            table: "Staff");

        migrationBuilder.DropColumn(
            name: "IdempotencyKey",
            table: "Bookings");
    }
}
