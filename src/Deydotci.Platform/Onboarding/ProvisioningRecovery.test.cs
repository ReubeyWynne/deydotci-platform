using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace Deydotci.Platform.Onboarding;

/// <summary>One PostgreSQL server that outlives the hosts started against it.</summary>
public sealed class RecoveryDatabase : IAsyncLifetime
{
    public PostgreSqlContainer Postgres { get; } = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public async ValueTask InitializeAsync() => await Postgres.StartAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync() => await Postgres.DisposeAsync();
}

/// <summary>A host against the shared database, with an optional probe that runs before each provisioning step.</summary>
public sealed class RecoveryHost(string connection, ProvisioningProbe probe) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseEnvironment("Development")
            .UseSetting("ConnectionStrings:Platform", connection)
            .UseSetting("Auth:DevelopmentSignIn", "true")
            .UseSetting("Wolverine:Solo", "true")
            .UseSetting("Logging:LogLevel:Default", "Critical")
            .ConfigureTestServices(services => services.AddSingleton(probe));
}

/// <summary>Stops the host at one step: the step never finishes, as if the process died while running it.</summary>
public sealed class StopAt(ProvisioningStage stage) : ProvisioningProbe
{
    private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task Reached => reached.Task;

    public override async Task BeforeAsync(ProvisioningStage step, CancellationToken cancellation)
    {
        if (step != stage) return;
        reached.TrySetResult();
        // Wolverine cancels the token when the host stops. The step then fails without doing its work.
        await Task.Delay(Timeout.Infinite, cancellation);
    }
}

public class ProvisioningRecoveryTests(RecoveryDatabase database) : IClassFixture<RecoveryDatabase>
{
    [Theory]
    [InlineData(Tenancy.StorageChoice.Shared)]
    [InlineData(Tenancy.StorageChoice.Dedicated)]
    public async Task HostThatStopsAfterTheTenantCommitFinishesOnRestart(Tenancy.StorageChoice storage)
    {
        var cancel = TestContext.Current.CancellationToken;
        var connection = database.Postgres.GetConnectionString();
        var name = $"Restart {storage} Ltd";
        string progress, orgPath;

        // The first host accepts the form and commits the tenant's chart and founding grant, then stops before the
        // founder's identity is linked.
        var stop = new StopAt(ProvisioningStage.IdentityLinked);
        await using (var first = new RecoveryHost(connection, stop))
        {
            using var founder = Browser.For(first);
            using var accepted = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
                new Dictionary<string, string> { ["name"] = name, ["founder"] = "Rae", ["storage"] = storage.ToString().ToLowerInvariant() });
            Assert.Equal(HttpStatusCode.Found, accepted.StatusCode);
            progress = accepted.Headers.Location!.OriginalString;
            await stop.Reached.WaitAsync(TimeSpan.FromSeconds(30), cancel);

            var request = Guid.ParseExact(progress["/provisioning/".Length..], "N");
            await using var control = first.Services.GetRequiredService<Tenancy.IControlPlaneStore>().QuerySession();
            var record = (await control.LoadAsync<ProvisioningRequest>(request, cancel))!;
            Assert.Equal(ProvisioningStatus.Accepted, record.Status);
            orgPath = "/orgs/" + record.Command().Organisation.ToTenantId();

            // Until the root is active, nothing in it is visible, and the founder sees only the progress page.
            await using (var tenant = first.Services.GetRequiredService<IDocumentStore>().QuerySession(orgPath["/orgs/".Length..]))
                Assert.Single(await tenant.Query<Access.MemberAccess>().ToListAsync(cancel));
            Assert.Equal(HttpStatusCode.NotFound, (await founder.Get(orgPath)).StatusCode);
            Assert.DoesNotContain(name, (await founder.Page("/")).Body!.TextContent);
            Assert.Equal(HttpStatusCode.OK, (await founder.Get(progress)).StatusCode);
        }

        // A second host against the same database finishes the work from the stored messages alone.
        await using var second = new RecoveryHost(connection, new ProvisioningProbe());
        using (second.CreateClient()) { }
        var id = Guid.ParseExact(progress["/provisioning/".Length..], "N");
        await ProgramTests.Provisioned(second.Services, id);
        await ProgramTests.AssertProvisionedOnce(second.Services, orgPath);

        await using var global = second.Services.GetRequiredService<Tenancy.IControlPlaneStore>().QuerySession();
        var placement = (await global.LoadAsync<Tenancy.OrganisationPlacement>(Guid.ParseExact(orgPath["/orgs/".Length..], "N"), cancel))!;
        Assert.Equal(storage, placement.Storage);
        Assert.DoesNotContain(await global.Query<ProvisioningSaga>().ToListAsync(cancel), saga => saga.Id == id);

        // A dedicated root has exactly its own database, and a shared root creates none.
        await using var server = new Npgsql.NpgsqlConnection(connection);
        await server.OpenAsync(cancel);
        await using var count = new Npgsql.NpgsqlCommand(
            "select count(*) from pg_database where datname = 'deydotci_' || @name", server);
        count.Parameters.AddWithValue("name", Tenancy.Placement.DedicatedDatabase(placement.Organisation));
        Assert.Equal(storage == Tenancy.StorageChoice.Dedicated ? 1L : 0L, (long)(await count.ExecuteScalarAsync(cancel))!);
    }
}
