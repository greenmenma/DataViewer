using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataViewer.Infrastructure.Storage.Migrations;

/// <inheritdoc />
public partial class _20261222214114_DataChangeLog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DataChangeLog",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                OperationId = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                ScreenId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                RowKeyJson = table.Column<string>(type: "TEXT", nullable: false),
                Action = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                ChangesJson = table.Column<string>(type: "TEXT", nullable: false),
                Result = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                At = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DataChangeLog", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DataChangeLog_At",
            table: "DataChangeLog",
            column: "At");

        migrationBuilder.CreateIndex(
            name: "IX_DataChangeLog_OperationId",
            table: "DataChangeLog",
            column: "OperationId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DataChangeLog");
    }
}
