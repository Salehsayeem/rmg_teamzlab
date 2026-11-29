using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Rmg.Database;

// Applies migrations (harness bootstrap; CLI reset reuses this). All tables live in public.
// Creates the target database first if it is missing.
public static class DbBootstrapper
{
    public static async Task MigrateAsync(string connectionString)
    {
        await EnsureDatabaseExistsAsync(connectionString);

        await using var db = new RmgDbContext(new DbContextOptionsBuilder<RmgDbContext>()
            .UseNpgsql(connectionString)
            .Options);

        await db.Database.MigrateAsync();
    }

    // CREATE DATABASE cannot run inside a transaction or against the target database itself, so the
    // probe and the create both go through the server's default `postgres` database with the same
    // credentials. Api and Workers can bootstrap concurrently — a lost race lands here as 42P04.
    private static async Task EnsureDatabaseExistsAsync(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var dbName = builder.Database ?? throw new InvalidOperationException("Connection string has no Database=.");
        builder.Database = "postgres";

        await using var conn = new NpgsqlConnection(builder.ConnectionString);
        await conn.OpenAsync();

        await using (var exists = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", conn))
        {
            exists.Parameters.AddWithValue("name", dbName);
            if (await exists.ExecuteScalarAsync() is not null)
                return;
        }

        try
        {
            // Identifier comes from the configured connection string, never user input.
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", conn);
            await create.ExecuteNonQueryAsync();
        }
        catch (PostgresException e) when (e.SqlState == "42P04")
        {
            // The other process won the race; the database is there, proceed.
        }
    }
}
