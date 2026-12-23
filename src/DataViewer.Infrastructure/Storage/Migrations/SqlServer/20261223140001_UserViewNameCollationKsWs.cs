using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataViewer.Infrastructure.Storage.Migrations.SqlServer;

/// <inheritdoc />
public partial class _20261223140001_UserViewNameCollationKsWs : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "ScreenId",
            table: "UserView",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: false,
            collation: "Latin1_General_100_CI_AS_KS_WS",
            oldClrType: typeof(string),
            oldType: "nvarchar(100)",
            oldMaxLength: 100);

        migrationBuilder.AlterColumn<string>(
            name: "Name",
            table: "UserView",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: false,
            collation: "Latin1_General_100_CI_AS_KS_WS",
            oldClrType: typeof(string),
            oldType: "nvarchar(100)",
            oldMaxLength: 100);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "ScreenId",
            table: "UserView",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(100)",
            oldMaxLength: 100,
            oldCollation: "Latin1_General_100_CI_AS_KS_WS");

        migrationBuilder.AlterColumn<string>(
            name: "Name",
            table: "UserView",
            type: "nvarchar(100)",
            maxLength: 100,
            nullable: false,
            oldClrType: typeof(string),
            oldType: "nvarchar(100)",
            oldMaxLength: 100,
            oldCollation: "Latin1_General_100_CI_AS_KS_WS");
    }
}
