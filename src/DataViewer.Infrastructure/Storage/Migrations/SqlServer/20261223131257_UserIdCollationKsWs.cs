using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataViewer.Infrastructure.Storage.Migrations.SqlServer;

/// <inheritdoc />
public partial class _20261223131257_UserIdCollationKsWs : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "UserId",
            table: "UserView",
            type: "nvarchar(256)",
            maxLength: 256,
            nullable: false,
            collation: "Latin1_General_100_CI_AS_KS_WS",
            oldClrType: typeof(string),
            oldType: "nvarchar(256)",
            oldMaxLength: 256,
            oldCollation: "Latin1_General_100_CI_AS");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterColumn<string>(
            name: "UserId",
            table: "UserView",
            type: "nvarchar(256)",
            maxLength: 256,
            nullable: false,
            collation: "Latin1_General_100_CI_AS",
            oldClrType: typeof(string),
            oldType: "nvarchar(256)",
            oldMaxLength: 256,
            oldCollation: "Latin1_General_100_CI_AS_KS_WS");
    }
}
