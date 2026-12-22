using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataViewer.Infrastructure.Storage.Migrations;

/// <inheritdoc />
public partial class _20261222092150_AccessLog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AccessLog",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                Path = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                Reason = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                At = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccessLog", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AccessLog_At",
            table: "AccessLog",
            column: "At");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AccessLog");
    }
}
