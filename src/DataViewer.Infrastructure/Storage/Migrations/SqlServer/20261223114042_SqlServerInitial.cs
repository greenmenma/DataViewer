using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataViewer.Infrastructure.Storage.Migrations.SqlServer;

/// <inheritdoc />
public partial class _20261223114042_SqlServerInitial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AccessLog",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                Path = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                Reason = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                At = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AccessLog", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ConfigDocument",
            columns: table => new
            {
                Type = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Id = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Version = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConfigDocument", x => new { x.Type, x.Id });
            });

        migrationBuilder.CreateTable(
            name: "ConfigHistory",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                EntityType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                EntityId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Version = table.Column<int>(type: "int", nullable: false),
                Action = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false, defaultValue: "Save"),
                Json = table.Column<string>(type: "nvarchar(max)", nullable: false),
                ChangedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                ChangedAt = table.Column<string>(type: "nvarchar(max)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConfigHistory", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "ConfigRevision",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false),
                Value = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ConfigRevision", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "DataChangeLog",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                OperationId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                ScreenId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                RowKeyJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Action = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                ChangesJson = table.Column<string>(type: "nvarchar(max)", nullable: false),
                Result = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                At = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DataChangeLog", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "IconAsset",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                ContentType = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                Data = table.Column<byte[]>(type: "varbinary(max)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IconAsset", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "UserView",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                UserId = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false, collation: "Latin1_General_100_CI_AS"),
                ScreenId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                Json = table.Column<string>(type: "nvarchar(max)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UserView", x => x.Id);
            });

        migrationBuilder.InsertData(
            table: "ConfigRevision",
            columns: new[] { "Id", "Value" },
            values: new object[] { 1, 1L });

        migrationBuilder.CreateIndex(
            name: "IX_AccessLog_At",
            table: "AccessLog",
            column: "At");

        migrationBuilder.CreateIndex(
            name: "IX_ConfigHistory_EntityType_EntityId_Version",
            table: "ConfigHistory",
            columns: new[] { "EntityType", "EntityId", "Version" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DataChangeLog_At",
            table: "DataChangeLog",
            column: "At");

        migrationBuilder.CreateIndex(
            name: "IX_DataChangeLog_OperationId",
            table: "DataChangeLog",
            column: "OperationId");

        migrationBuilder.CreateIndex(
            name: "IX_UserView_UserId_ScreenId_Kind_Name",
            table: "UserView",
            columns: new[] { "UserId", "ScreenId", "Kind", "Name" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AccessLog");

        migrationBuilder.DropTable(
            name: "ConfigDocument");

        migrationBuilder.DropTable(
            name: "ConfigHistory");

        migrationBuilder.DropTable(
            name: "ConfigRevision");

        migrationBuilder.DropTable(
            name: "DataChangeLog");

        migrationBuilder.DropTable(
            name: "IconAsset");

        migrationBuilder.DropTable(
            name: "UserView");
    }
}
