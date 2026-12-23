using Marten;
using Microsoft.Extensions.Hosting;
using Npgsql;

namespace Deydotci.Platform.Tenancy;

/// <summary>Creates the shared tenant database before Marten and Wolverine start.</summary>
public sealed class PlacementStartup(TenantDatabaseOptions options) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        TenantDatabases.CreateIfMissingAsync(options.ServerConnectionString, options.Prefix + Placement.SharedDatabase, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

/// <summary>
/// Eagerly creates all Marten tenant tables on startup under an advisory lock so multiple platform copies never
/// race on schema creation or lazily create a partitioned table missing a newly provisioned tenant's partition.
/// </summary>
public sealed class TenantSchemaStartup(IDocumentStore tenants, TenantDatabaseOptions options) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(options.ServerConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using (var lockCommand = new NpgsqlCommand("select pg_advisory_lock(hashtext('deydotci-tenant-schema'))", connection))
            await lockCommand.ExecuteNonQueryAsync(cancellationToken);
        try
        {
            await tenants.Storage.ApplyAllConfiguredChangesToDatabaseAsync();
        }
        finally
        {
            await using var unlockCommand = new NpgsqlCommand("select pg_advisory_unlock(hashtext('deydotci-tenant-schema'))", connection);
            await unlockCommand.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
