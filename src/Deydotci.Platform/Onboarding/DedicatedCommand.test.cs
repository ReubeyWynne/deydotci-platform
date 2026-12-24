using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using Deydotci.Platform.Api;
using Deydotci.Platform.Tenancy;
using JasperFx.CommandLine;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace Deydotci.Platform.Onboarding;

/// <summary>Requests for dedicated databases through the pages, staff's command and PostgreSQL.</summary>
[Verifies(typeof(DedicatedCommand)), Verifies(typeof(ProvisioningRequests)), Verifies(typeof(ProvisioningEndpoints))]
[Verifies(typeof(ProvisioningSaga), nameof(ProvisioningSaga.Start)), Verifies(typeof(ProvisioningSaga), nameof(ProvisioningSaga.Handle)), Verifies(typeof(ProvisioningSaga), nameof(ProvisioningSaga.NotFound))]
[Trait("Category", "slow")]
public class DedicatedCommandTests(RecoveryDatabase database) : IClassFixture<RecoveryDatabase>
{
    private static async Task<(bool Succeeded, string Output)> Run(RecoveryHost host, params string[] arguments)
    {
        // The arguments go through the same parser as on the command line.
        var commands = new CommandFactory();
        commands.RegisterCommand<DedicatedCommand>();
        var input = Assert.IsType<DedicatedInput>(commands.BuildRun(["dedicated", .. arguments]).Input);
        await using var output = new StringWriter();
        var succeeded = await DedicatedCommand.RunAsync(input, host.Services, output, TestContext.Current.CancellationToken);
        return (succeeded, output.ToString());
    }

    private static async Task<(string Progress, string Id)> Request(Browser founder, string name)
    {
        using var accepted = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = name, ["storage"] = "dedicated" });
        var progress = accepted.Headers.Location!.OriginalString;
        return (progress, progress["/provisioning/".Length..]);
    }

    private static async Task<ProvisioningRequest> Stored(RecoveryHost host, string id)
    {
        await using var session = host.Services.GetRequiredService<IControlPlaneStore>().QuerySession();
        return (await session.LoadAsync<ProvisioningRequest>(Guid.ParseExact(id, "N"), TestContext.Current.CancellationToken))!;
    }

    private async Task<bool> HasDatabase(ProvisioningRequest request)
    {
        await using var server = new NpgsqlConnection(database.Postgres.GetConnectionString());
        await server.OpenAsync(TestContext.Current.CancellationToken);
        await using var count = new NpgsqlCommand("select count(*) from pg_database where datname = 'deydotci_' || @name", server);
        count.Parameters.AddWithValue("name", Placement.DedicatedDatabase(request.Root));
        return (long)(await count.ExecuteScalarAsync(TestContext.Current.CancellationToken))! == 1;
    }

    [Fact]
    public async Task DedicatedDatabaseIsCreatedOnlyAfterStaffApprove()
    {
        await using var host = new RecoveryHost(database.Postgres.GetConnectionString(), new ProvisioningProbe());
        using var founder = host.NewBrowser();
        await founder.SignUp("Dee");
        var (progress, id) = await Request(founder, "Approved Ltd");

        // The founder sees that the request waits. A retry, which the page doesn't offer, starts nothing.
        Assert.Contains("Approved Ltd is waiting for approval", (await founder.Page(progress)).Body!.TextContent);
        using (var retry = await founder.Post(progress + "/retry", new Dictionary<string, string>())) Assert.Equal(HttpStatusCode.Found, retry.StatusCode);
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        var waiting = await Stored(host, id);
        Assert.Equal(ProvisioningStatus.AwaitingApproval, waiting.Status);
        Assert.False(await HasDatabase(waiting));

        // Staff find it, and an approval without a name counts for nothing.
        var (_, list) = await Run(host);
        Assert.Contains(id, list);
        Assert.Contains("Approved Ltd, requested by Dee", list);
        Assert.False((await Run(host, "approve", id)).Succeeded);
        Assert.Equal(ProvisioningStatus.AwaitingApproval, (await Stored(host, id)).Status);

        var (approved, output) = await Run(host, "approve", id, "--by", "Stef Vos");
        Assert.True(approved, output);
        Assert.Contains("the organisation is open", output);
        await ProgramTests.AssertProvisionedOnce(host.Services, await founder.Opened(progress));
        Assert.True(await HasDatabase(waiting));

        // The first answer stands, and the request no longer waits.
        Assert.False((await Run(host, "decline", id, "--by", "Sam")).Succeeded);
        var stored = await Stored(host, id);
        Assert.Equal((ProvisioningStatus.Completed, true, "Stef Vos"), (stored.Status, stored.Decision!.Approved, stored.Decision.By));
        Assert.DoesNotContain(id, (await Run(host)).Output);
    }

    [Fact]
    public async Task DeclinedRequestCreatesNothingAndSaysSo()
    {
        await using var host = new RecoveryHost(database.Postgres.GetConnectionString(), new ProvisioningProbe());
        using var founder = host.NewBrowser();
        await founder.SignUp("Dov");
        var (progress, id) = await Request(founder, "Declined Ltd");

        Assert.True((await Run(host, "decline", id, "--by", "Stef")).Succeeded);

        using (var refused = await founder.Get(progress))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains("staff declined", (await Browser.Read(refused)).Body!.TextContent);
        }
        // Neither a later approval nor the founder's retry brings it back.
        Assert.False((await Run(host, "approve", id, "--by", "Sam")).Succeeded);
        using (await founder.Post(progress + "/retry", new Dictionary<string, string>())) { }
        await Task.Delay(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
        var stored = await Stored(host, id);
        Assert.Equal(ProvisioningStatus.Failed, stored.Status);
        Assert.False(await HasDatabase(stored));
        Assert.DoesNotContain("Declined Ltd", (await founder.Page("/")).Body!.TextContent);
    }

    [Fact]
    public async Task RacingAnswersCountOnce()
    {
        await using var host = new RecoveryHost(database.Postgres.GetConnectionString(), new ProvisioningProbe());
        using var founder = host.NewBrowser();
        await founder.SignUp("Dax");
        for (var round = 0; round < 8; round++)
        {
            var (_, id) = await Request(founder, $"Raced {round} Ltd");

            var answers = await Task.WhenAll(Run(host, "approve", id, "--by", "Ann"), Run(host, "decline", id, "--by", "Dan"));

            // Whoever won, both commands report the same decision, and a database exists only if it was an approval.
            var stored = await Stored(host, id);
            Assert.All(answers, answer => Assert.Contains($"by {stored.Decision!.By} at", answer.Output));
            Assert.Single(answers, answer => answer.Succeeded);
            if (stored.Decision!.Approved) await founder.Opened("/provisioning/" + id);
            Assert.Equal(stored.Decision.Approved, await HasDatabase(stored));
        }
    }

    [Fact]
    public async Task UnknownRequestIsReported()
    {
        await using var host = new RecoveryHost(database.Postgres.GetConnectionString(), new ProvisioningProbe());
        Assert.Equal((false, "No such request exists." + Environment.NewLine), await Run(host, "approve", Guid.NewGuid().ToString("N"), "--by", "Stef"));
    }
}
