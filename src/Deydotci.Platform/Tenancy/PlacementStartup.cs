using Microsoft.Extensions.Hosting;

namespace Deydotci.Platform.Tenancy;

/// <summary>Creates the shared tenant database before Marten and Wolverine start.</summary>
public sealed class PlacementStartup(TenantDatabaseOptions options) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken) =>
        TenantDatabases.CreateIfMissingAsync(options.ServerConnectionString, options.Prefix + Placement.SharedDatabase, cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
