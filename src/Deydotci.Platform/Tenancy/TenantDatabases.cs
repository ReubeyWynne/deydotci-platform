using Deydotci.Platform.Shared;
using Marten;
using Npgsql;
using Weasel.Postgresql.Connections;

namespace Deydotci.Platform.Tenancy;

/// <summary>
/// Creates the PostgreSQL databases that hold tenants and registers them in Marten's sharded pool. Every step is
/// safe to repeat, so an interrupted provisioning can run again from the start.
/// </summary>
public sealed class TenantDatabases(IDocumentStore tenants, TenantDatabaseOptions options)
{
    public string ConnectionStringFor(string databaseId) =>
        new NpgsqlConnectionStringBuilder(options.ServerConnectionString) { Database = options.Prefix + databaseId }.ConnectionString;

    /// <summary>Creates the database when it is missing. PostgreSQL has no CREATE DATABASE IF NOT EXISTS.</summary>
    public static async Task CreateIfMissingAsync(string serverConnectionString, string database, CancellationToken cancellation)
    {
        await using var connection = new NpgsqlConnection(serverConnectionString);
        await connection.OpenAsync(cancellation);
        await using var exists = new NpgsqlCommand("select 1 from pg_database where datname = @name", connection);
        exists.Parameters.AddWithValue("name", database);
        if (await exists.ExecuteScalarAsync(cancellation) is not null) return;
        // The name comes from a GUID and a configured prefix, never from user input. Quoting keeps it literal.
        await using var create = new NpgsqlCommand($"create database \"{database.Replace("\"", "\"\"")}\"", connection);
        try
        {
            await create.ExecuteNonQueryAsync(cancellation);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.UniqueViolation)
        {
            // A concurrent retry created it first.
        }
    }

    /// <summary>
    /// Makes sure that the database exists, is in the pool and holds the organisation's tenant. Creating a database is
    /// a side effect outside any transaction, so each part checks what already exists and does only what is missing.
    /// </summary>
    public async Task PrepareAsync(RootOrganisationId organisation, StorageChoice storage, string databaseId, CancellationToken cancellation)
    {
        if (storage == StorageChoice.Dedicated)
        {
            await CreateIfMissingAsync(options.ServerConnectionString, options.Prefix + databaseId, cancellation);
            await tenants.Advanced.AddDatabaseToPoolAsync(databaseId, ConnectionStringFor(databaseId), cancellation);
            var database = await tenants.Storage.FindOrCreateDatabase(databaseId);
            await database.ApplyAllConfiguredChangesToDatabaseAsync();
        }
        await tenants.Advanced.AddTenantToShardAsync(organisation.ToTenantId(), databaseId, cancellation);
    }
}

/// <summary>
/// The server that holds tenant databases, and the prefix of their names. The shared tenant database is
/// <c>{Prefix}shared</c>, and a dedicated one is <c>{Prefix}org_{organisation}</c>.
/// </summary>
public sealed record TenantDatabaseOptions(string ServerConnectionString, string Prefix);

/// <summary>Opens at most a few connections to each database, for a command that runs beside the server.</summary>
public sealed class LimitedDataSources : INpgsqlDataSourceFactory
{
    public static string Limit(string connectionString) => new NpgsqlConnectionStringBuilder(connectionString) { MaxPoolSize = 5 }.ConnectionString;

    public NpgsqlDataSource Create(string connectionString) => NpgsqlDataSource.Create(Limit(connectionString));

    public NpgsqlDataSource Create(string masterConnectionString, string databaseName) =>
        Create(new NpgsqlConnectionStringBuilder(masterConnectionString) { Database = databaseName }.ConnectionString);
}
