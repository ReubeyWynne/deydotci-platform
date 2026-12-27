using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Deydotci.Platform.Api;
using Marten;
using Microsoft.AspNetCore.Hosting;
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
public sealed class RecoveryHost(string connection, ProvisioningProbe probe) : PlatformHost
{
    protected override string Connection => connection;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Wolverine:Solo", "true").ConfigureTestServices(services => services.AddSingleton(probe));
    }
}

/// <summary>Runs an action when disposed.</summary>
public sealed class Cleanup(Action action) : IDisposable
{
    public void Dispose() => action();
}

/// <summary>Runs a test's own code before each step.</summary>
public sealed class ScriptedProbe(Func<ProvisioningStage, CancellationToken, Task> before) : ProvisioningProbe
{
    public override Task BeforeAsync(ProvisioningStage step, CancellationToken cancellation) => before(step, cancellation);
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
[Verifies(typeof(ProvisioningEndpoints)), Verifies(typeof(ProvisioningRequests)), Verifies(typeof(Tenancy.TenantDatabases))]
[Trait("Category", "slow")]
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
            using var founder = first.NewBrowser();
            await founder.SignUp("Rae");
            using var accepted = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
                new Dictionary<string, string> { ["name"] = name, ["storage"] = storage.ToString().ToLowerInvariant() });
            Assert.Equal(HttpStatusCode.Found, accepted.StatusCode);
            progress = accepted.Headers.Location!.OriginalString;
            if (storage == Tenancy.StorageChoice.Dedicated) await first.Approve(progress);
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
    [InlineData(ProvisioningStage.StoragePrepared, Tenancy.StorageChoice.Dedicated)]
    [InlineData(ProvisioningStage.IdentityLinked, Tenancy.StorageChoice.Shared)]
    [Verifies(typeof(ProvisioningSaga), nameof(ProvisioningSaga.Handle))]
    public async Task StepThatRunsOutOfRetriesPausesTheRequestUntilTheFounderRetries(ProvisioningStage stage, Tenancy.StorageChoice storage)
    {
        // PrepareStorage is the message that Start returns. LinkFounder is one that a later reply sends. The saga must
        // hear about both.
        var cancel = TestContext.Current.CancellationToken;
        var probe = new FailAt(stage);
        await using var host = new RecoveryHost(database.Postgres.GetConnectionString(), probe);
        using var founder = host.NewBrowser();
        await founder.SignUp("Sol");
        var name = $"Fault {stage} Ltd";
        using var accepted = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = name, ["storage"] = storage.ToString().ToLowerInvariant() });
        var progress = accepted.Headers.Location!.OriginalString;
        if (storage == Tenancy.StorageChoice.Dedicated) await host.Approve(progress);
        var id = Guid.ParseExact(progress["/provisioning/".Length..], "N");
        var control = host.Services.GetRequiredService<Tenancy.IControlPlaneStore>();

        // Every retry fails, so Wolverine dead-letters the step and the saga hears about it. The request leaves
        // Accepted with a safe reason, and the root stays hidden.
        var record = await WaitFor(control, id, ProvisioningStatus.Stalled);
        // Every retry ran. The durable inbox may also hand the same step to a second delivery while the first retries,
        // so the count is a lower bound. Each step is safe to repeat.
        Assert.True(probe.Attempts >= ProvisioningRetries.Cooldowns.Length + 1, $"The step ran {probe.Attempts} times.");
        Assert.Equal(ProvisioningSaga.PausedReason, record.Failure);
        var orgPath = "/orgs/" + record.Root.ToTenantId();
        Assert.Equal(HttpStatusCode.NotFound, (await founder.Get(orgPath)).StatusCode);
        Assert.DoesNotContain(name, (await founder.Page("/")).Body!.TextContent);
        await using (var session = control.QuerySession())
            Assert.False((await session.LoadAsync<Tenancy.OrganisationPlacement>(record.Organisation, cancel))!.IsActive);
        var paused = await founder.Page(progress);
        Assert.Contains(ProvisioningSaga.PausedReason, paused.Body!.TextContent);
        Assert.DoesNotContain("unavailable", paused.Body!.TextContent);

        // Once the database is back, the founder's retry resumes the same request with the same IDs.
        probe.Failing = false;
        using (var retry = await founder.Submit(paused, "Retry"))
            Assert.Equal(progress, retry.Headers.Location!.OriginalString);
        Assert.Equal(orgPath, await founder.Opened(progress));
        await ProgramTests.AssertProvisionedOnce(host.Services, orgPath);
    }

    [Fact]
    public async Task ProvisioningFinishesByItselfWhenTheControlPlaneComesBack()
    {
        var cancel = TestContext.Current.CancellationToken;
        var connection = database.Postgres.GetConnectionString();
        var controlPlane = new Npgsql.NpgsqlConnectionStringBuilder(connection).Database!;
        var admin = new Npgsql.NpgsqlConnectionStringBuilder(connection) { Database = "template1", Pooling = false }.ConnectionString;
        async Task Allow(bool allowed)
        {
            await using var server = new Npgsql.NpgsqlConnection(admin);
            await server.OpenAsync(CancellationToken.None);
            await using (var alter = new Npgsql.NpgsqlCommand($"alter database \"{controlPlane}\" allow_connections {allowed}", server))
                await alter.ExecuteNonQueryAsync(CancellationToken.None);
            if (!allowed)
            {
                await using var kill = new Npgsql.NpgsqlCommand(
                    "select pg_terminate_backend(pid) from pg_stat_activity where datname = @name and pid <> pg_backend_pid()", server);
                kill.Parameters.AddWithValue("name", controlPlane);
                await kill.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }

        // The control plane goes away just before the founder's link, longer than every retry of that step, and returns.
        Task? outage = null;
        var probe = new ScriptedProbe(async (step, _) =>
        {
            if (step != ProvisioningStage.IdentityLinked || outage is not null) return;
            await Allow(false);
            outage = Task.Run(async () => { await Task.Delay(TimeSpan.FromSeconds(30)); await Allow(true); });
        });
        // The outage closes pooled connections that other tests in this class would reuse, so they are cleared after it.
        using var clearPools = new Cleanup(Npgsql.NpgsqlConnection.ClearAllPools);
        await using var host = new RecoveryHost(connection, probe);
        using var founder = host.NewBrowser();
        await founder.SignUp("Oti");
        using var accepted = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Outage Ltd", ["storage"] = "dedicated" });
        var progress = accepted.Headers.Location!.OriginalString;
        await host.Approve(progress);
        var id = Guid.ParseExact(progress["/provisioning/".Length..], "N");

        // While the control plane is down, the step's retries run out and Wolverine can't store the dead letter either.
        // It schedules the step again instead, and once the control plane is back, the step runs and the request
        // finishes by itself.
        var deadline = DateTime.UtcNow.AddSeconds(120);
        ProvisioningRequest? record = null;
        while (DateTime.UtcNow < deadline)
        {
            await Task.Delay(250, cancel);
            if (outage is not { IsCompleted: true }) continue;
            try
            {
                await using var session = host.Services.GetRequiredService<Tenancy.IControlPlaneStore>().QuerySession();
                record = await session.LoadAsync<ProvisioningRequest>(id, cancel);
            }
            catch (Npgsql.NpgsqlException) { continue; }
            if (record?.Status == ProvisioningStatus.Completed) break;
        }
        Assert.Equal(ProvisioningStatus.Completed, record?.Status);
        await ProgramTests.AssertProvisionedOnce(host.Services, await founder.Opened(progress));
    }

    [Fact]
    [Verifies(typeof(ProvisioningSaga), nameof(ProvisioningSaga.Configure))]
    public async Task ConcurrentRepliesMoveTheSagaOnce()
    {
        // Storage preparation never confirms by itself, so the test sends the confirmations. The next step only counts.
        var commits = 0;
        var probe = new ScriptedProbe(async (step, cancellation) =>
        {
            if (step == ProvisioningStage.StoragePrepared) await Task.Delay(Timeout.Infinite, cancellation);
            if (step == ProvisioningStage.FoundingAccessCommitted)
            {
                Interlocked.Increment(ref commits);
                await Task.Delay(Timeout.Infinite, cancellation);
            }
        });
        await using var host = new RecoveryHost(database.Postgres.GetConnectionString(), probe);
        var request = ProvisioningRequest.Create(Guid.NewGuid(), Shared.IdentityId.New(), "Race Saga Ltd", "Ras",
            Tenancy.StorageChoice.Shared);
        using var scope = host.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<Wolverine.IMessageBus>();
        await bus.InvokeAsync(new StartProvisioning(request), TestContext.Current.CancellationToken);

        // Eight copies of the same confirmation arrive at once on the durable queue.
        var confirmation = new ProvisioningStepCompleted(request.Id, ProvisioningStage.StoragePrepared, request.Organisation, request.Founder);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => bus.SendAsync(confirmation).AsTask()));

        // One copy moves the saga, and the saga sends one CommitFoundingAccess. The others reload it and change nothing.
        var control = host.Services.GetRequiredService<Tenancy.IControlPlaneStore>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        ProvisioningSaga? saga = null;
        while (DateTime.UtcNow < deadline && saga?.Stage != ProvisioningStage.StoragePrepared)
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            await using var session = control.QuerySession();
            saga = await session.LoadAsync<ProvisioningSaga>(request.Id, TestContext.Current.CancellationToken);
        }
        Assert.Equal(ProvisioningStage.StoragePrepared, saga?.Stage);
        await Task.Delay(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
        Assert.Equal(1, commits);
        await using (var session = control.QuerySession())
            Assert.Equal(ProvisioningStage.StoragePrepared,
                (await session.LoadAsync<ProvisioningSaga>(request.Id, TestContext.Current.CancellationToken))!.Stage);
    }

    [Fact]
    public async Task ResumeOfAMovingOrFinishedSagaDuplicatesNothing()
    {
        await using var host = new RecoveryHost(database.Postgres.GetConnectionString(), new ProvisioningProbe());
        using var founder = host.NewBrowser();
        await founder.SignUp("Rue");
        using var accepted = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Resume Ltd", ["storage"] = "dedicated" });
        var progress = accepted.Headers.Location!.OriginalString;
        await host.Approve(progress);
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
