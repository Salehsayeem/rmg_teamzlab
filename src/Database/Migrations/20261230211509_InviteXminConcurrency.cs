using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Rmg.Database.Migrations
{
    // Model-only: xmin is a PostgreSQL system column, so the AddColumn/DropColumn below emit no DDL
    // (the generated script is just the history-row insert). The migration exists so the snapshot
    // records invite's concurrency token.
    /// <inheritdoc />
    public partial class InviteXminConcurrency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<uint>(
                name: "xmin",
                table: "invite",
                type: "xid",
                rowVersion: true,
                nullable: false,
                defaultValue: 0u);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "xmin",
                table: "invite");
        }
    }
}
