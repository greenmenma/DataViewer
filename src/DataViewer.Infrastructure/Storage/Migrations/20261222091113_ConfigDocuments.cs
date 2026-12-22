using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataViewer.Infrastructure.Storage.Migrations;

/// <inheritdoc />
public partial class _20261222091113_ConfigDocuments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "Action",
            table: "ConfigHistory",
            type: "TEXT",
            maxLength: 10,
            nullable: false,
            defaultValue: "Save");

        migrationBuilder.CreateTable(
            name: "ConfigDocument",
            columns: table => new
            {
                Type = table.Column<string>(type: "TEXT", maxLength: 50, nullable: false),
                Id = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                Json = table.Column<string>(type: "TEXT", nullable: false),
                Version = table.Column<int>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConfigDocument", x => new { x.Type, x.Id });
            });

        migrationBuilder.CreateTable(
            name: "ConfigRevision",
            columns: table => new
            {
                Id = table.Column<int>(type: "INTEGER", nullable: false),
                Value = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConfigRevision", x => x.Id);
            });

        migrationBuilder.InsertData(
            table: "ConfigRevision",
            columns: new[] { "Id", "Value" },
            values: new object[] { 1, 1L });

        // 段階 1 で保存した設定を引き継ぐ
        migrationBuilder.Sql(
            """
            INSERT INTO "ConfigDocument" ("Type", "Id", "Json", "Version")
            SELECT 'AppSetting', "Key", "ValueJson", "Version" FROM "AppSetting";
            """);

        migrationBuilder.DropTable(
            name: "AppSetting");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ConfigDocument");

        migrationBuilder.DropTable(
            name: "ConfigRevision");

        migrationBuilder.DropColumn(
            name: "Action",
            table: "ConfigHistory");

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
    }
}
