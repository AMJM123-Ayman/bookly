using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Bookly.Infrastructure.Data.Migrations;

/// <inheritdoc />
public partial class _20261203100148_StaffPhotosAndCovers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "PhotoUrl",
            table: "Staff",
            type: "TEXT",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "CoverUrl",
            table: "Businesses",
            type: "TEXT",
            maxLength: 500,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "PhotoUrl",
            table: "Staff");

        migrationBuilder.DropColumn(
            name: "CoverUrl",
            table: "Businesses");
    }
}
