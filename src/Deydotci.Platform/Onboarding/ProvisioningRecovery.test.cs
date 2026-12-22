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
public sealed class RecoveryHost(string connection, ProvisioningProbe probe, TimeSpan? stalledAfter = null) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseEnvironment("Development")
            .UseSetting("ConnectionStrings:Platform", connection)
            .UseSetting("Auth:DevelopmentSignIn", "true")
            .UseSetting("Wolverine:Solo", "true")
            .UseSetting("Logging:LogLevel:Default", "Critical")
            // The reconciler stays out of the way unless a test sets a short threshold.
            .UseSetting("Provisioning:ReconcileEvery", (stalledAfter is null ? TimeSpan.FromHours(1) : TimeSpan.FromMilliseconds(200)).ToString())
            .UseSetting("Provisioning:StalledAfter", (stalledAfter ?? TimeSpan.FromHours(1)).ToString())
            .ConfigureTestServices(services => services.AddSingleton(probe));
}

/// <summary>Makes one step meet a transient database failure on every attempt until the test heals it.</summary>
public sealed class FailAt(ProvisioningStage stage) : ProvisioningProbe
{
    private int attempts;

    public bool Failing { get; set; } = true;

    public int Attempts => attempts;

    public override Task BeforeAsync(ProvisioningStage step, CancellationToken cancellation)
    {
        if (step != stage || !Failing) return Task.CompletedTask;
        Interlocked.Increment(ref attempts);
        throw new Npgsql.NpgsqlException("The database is unavailable.");
    }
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

[Verifies(typeof(ProvisioningSaga), nameof(ProvisioningSaga.Start)), Verifies(typeof(ProvisioningSaga), nameof(ProvisioningSaga.Handle)), Verifies(typeof(ProvisioningStepHandler), nameof(ProvisioningStepHandler.Handle)), Verifies(typeof(ProvisioningProgress))]
[Verifies(typeof(Web.Endpoints), nameof(Web.Endpoints.MapPlatform)), Verifies(typeof(Tenancy.TenantDatabases))]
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

    [Theory]
    [InlineData(Tenancy.StorageChoice.Shared, false)]
    [InlineData(Tenancy.StorageChoice.Dedicated, true)]
    [Verifies(typeof(ProvisioningReconciler), nameof(ProvisioningReconciler.ReconcileAsync)), Verifies(typeof(Web.MessagePage), "Scaffold")]
    public async Task ExhaustedRetriesStallTheRequestUntilItResumes(Tenancy.StorageChoice storage, bool byReconciler)
    {
        var cancel = TestContext.Current.CancellationToken;
        var probe = new FailAt(ProvisioningStage.StoragePrepared);
        await using var host = new RecoveryHost(database.Postgres.GetConnectionString(), probe,
            byReconciler ? TimeSpan.FromSeconds(1) : null);
        using var founder = Browser.For(host);
        var name = $"Stall {storage} Ltd";
        using var accepted = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = name, ["founder"] = "Sol", ["storage"] = storage.ToString().ToLowerInvariant() });
        var progress = accepted.Headers.Location!.OriginalString;
        var id = Guid.ParseExact(progress["/provisioning/".Length..], "N");
        var control = host.Services.GetRequiredService<Tenancy.IControlPlaneStore>();

        // Every retry fails, so the request stalls with a visible status, and the root stays hidden.
        var record = await WaitFor(control, id, ProvisioningStatus.Stalled);
        // The founder's variant has no reconciler, so the step ran exactly its retries.
        if (byReconciler) Assert.True(probe.Attempts >= ProvisioningRetries.LastAttempt);
        else Assert.Equal(ProvisioningRetries.LastAttempt, probe.Attempts);
        var orgPath = "/orgs/" + record.Root.ToTenantId();
        Assert.Equal(HttpStatusCode.NotFound, (await founder.Get(orgPath)).StatusCode);
        Assert.DoesNotContain(name, (await founder.Page("/")).Body!.TextContent);
        await using (var session = control.QuerySession())
            Assert.False((await session.LoadAsync<Tenancy.OrganisationPlacement>(record.Organisation, cancel))!.IsActive);

        // Once the database is back, the reconciler or the founder's retry resumes the same request.
        if (!byReconciler)
        {
            var paused = await founder.Page(progress);
            Assert.Contains("paused", paused.Body!.TextContent);
            probe.Failing = false;
            using var retry = await founder.Submit(paused, "Retry provisioning");
            Assert.Equal(progress, retry.Headers.Location!.OriginalString);
        }
        probe.Failing = false;
        Assert.Equal(orgPath, await founder.Opened(progress));
        await ProgramTests.AssertProvisionedOnce(host.Services, orgPath);
    }

    [Fact]
    public async Task ResumeOfAMovingOrFinishedSagaDuplicatesNothing()
    {
        await using var host = new RecoveryHost(database.Postgres.GetConnectionString(), new ProvisioningProbe());
        using var founder = Browser.For(host);
        using var accepted = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Resume Ltd", ["founder"] = "Rue", ["storage"] = "dedicated" });
        var progress = accepted.Headers.Location!.OriginalString;
        var id = Guid.ParseExact(progress["/provisioning/".Length..], "N");

        // Extra resumes while the saga runs and after it ends send steps again, which find their work done.
        using (var scope = host.Services.CreateScope())
        {
            var bus = scope.ServiceProvider.GetRequiredService<Wolverine.IMessageBus>();
            for (var i = 0; i < 3; i++) await bus.SendAsync(new ResumeProvisioning(id));
        }
        var orgPath = await founder.Opened(progress);
        using (var scope = host.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<Wolverine.IMessageBus>().InvokeAsync(new ResumeProvisioning(id),
                TestContext.Current.CancellationToken);
        await ProgramTests.AssertProvisionedOnce(host.Services, orgPath);
    }

    private static async Task<ProvisioningRequest> WaitFor(Tenancy.IControlPlaneStore control, Guid id, ProvisioningStatus status)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            await using (var session = control.QuerySession())
                if (await session.LoadAsync<ProvisioningRequest>(id, TestContext.Current.CancellationToken) is { } record && record.Status == status)
                    return record;
            Assert.True(DateTime.UtcNow < deadline, $"The request didn't reach {status} within 30 seconds.");
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }
}
