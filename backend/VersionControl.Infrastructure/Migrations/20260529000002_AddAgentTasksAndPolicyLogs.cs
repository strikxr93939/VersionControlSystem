using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VersionControl.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddAgentTasksAndPolicyLogs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // AgentTasks
            migrationBuilder.CreateTable(
                name: "AgentTasks",
                columns: table => new
                {
                    Id          = table.Column<Guid>(type: "TEXT", nullable: false),
                    ComputerName = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    TaskType    = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    Status      = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "Pending"),
                    Arguments   = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    ExitCode    = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    Output      = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    CreatedAt   = table.Column<DateTime>(type: "TEXT", nullable: false),
                    StartedAt   = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CompletedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    CreatedBy   = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentTasks", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AgentTasks_ComputerName_Status",
                table: "AgentTasks",
                columns: new[] { "ComputerName", "Status" });

            // PolicyDeletionLogs
            migrationBuilder.CreateTable(
                name: "PolicyDeletionLogs",
                columns: table => new
                {
                    Id             = table.Column<Guid>(type: "TEXT", nullable: false),
                    PolicyId       = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProgramPattern = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    MinVersion     = table.Column<string>(type: "TEXT", nullable: true),
                    MaxVersion     = table.Column<string>(type: "TEXT", nullable: true),
                    BlockType      = table.Column<int>(type: "INTEGER", nullable: false, defaultValue: 0),
                    Workshop       = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    Message        = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    WasActive      = table.Column<bool>(type: "INTEGER", nullable: false, defaultValue: false),
                    Reason         = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    DeletedBy      = table.Column<string>(type: "TEXT", nullable: false, defaultValue: ""),
                    DeletedAt      = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PolicyDeletionLogs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PolicyDeletionLogs_DeletedAt",
                table: "PolicyDeletionLogs",
                column: "DeletedAt");

            // LastSeen index on Computers (for offline detection performance)
            migrationBuilder.CreateIndex(
                name: "IX_Computers_LastSeen",
                table: "Computers",
                column: "LastSeen");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "AgentTasks");
            migrationBuilder.DropTable(name: "PolicyDeletionLogs");
            migrationBuilder.DropIndex(name: "IX_Computers_LastSeen", table: "Computers");
        }
    }
}
