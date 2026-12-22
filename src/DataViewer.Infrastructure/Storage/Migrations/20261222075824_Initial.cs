using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataViewer.Infrastructure.Storage.Migrations;

/// <inheritdoc />
public partial class _20261222075824_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AppSetting",
            columns: table => new
            {
                Key = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                ValueJson = table.Column<string>(type: "TEXT", nullable: false),
                Version = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AppSetting", x => x.Key);
            });

        migrationBuilder.CreateTable(
            name: "ConfigHistory",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                EntityType = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                EntityId = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Version = table.Column<int>(type: "INTEGER", nullable: false),
                Json = table.Column<string>(type: "TEXT", nullable: false),
                ChangedBy = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                ChangedAt = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConfigHistory", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_ConfigHistory_EntityType_EntityId_Version",
            table: "ConfigHistory",
            columns: new[] { "EntityType", "EntityId", "Version" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AppSetting");

        migrationBuilder.DropTable(
            name: "ConfigHistory");
    }
}
