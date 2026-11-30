using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Rmg.Database.Migrations;

// Sampling's cross-module composite FK (ruling W2-b: no EF navigation across modules) as raw SQL,
// kept out of the scaffolded SamplingTables in a hand-written migration that always sorts after it —
// dotnet ef will never touch or duplicate this file (CrossModuleFks precedent).
//   fk_sampling_round_style_version (tenant_id, style_version_id) → style_version (tenant_id, id)
[DbContext(typeof(RmgDbContext))]
[Migration("99991231235961_004_SamplingFks")]
public sealed class SamplingFks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            "ALTER TABLE sampling_round ADD CONSTRAINT fk_sampling_round_style_version " +
            "FOREIGN KEY (tenant_id, style_version_id) REFERENCES style_version (tenant_id, id);");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("ALTER TABLE sampling_round DROP CONSTRAINT fk_sampling_round_style_version;");
    }
}
