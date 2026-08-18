using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VersionControl.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPolicyPatternToViolations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Add PolicyPattern column to Violations table.
            // DEFAULT '' keeps existing rows valid.
            migrationBuilder.AddColumn<string>(
                name: "PolicyPattern",
                table: "Violations",
                type: "TEXT",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PolicyPattern",
                table: "Violations");
        }
    }
}
