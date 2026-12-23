using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Xunit;

namespace Deydotci.Platform.Onboarding;

/// <summary>Runs a test's own code around each step of a join.</summary>
public sealed class ScriptedJoinProbe : JoinProbe
{
    public Func<JoinStage, CancellationToken, Task> Before { get; set; } = (_, _) => Task.CompletedTask;
    public Func<JoinStage, CancellationToken, Task> After { get; set; } = (_, _) => Task.CompletedTask;

    public override Task BeforeAsync(JoinStage step, CancellationToken cancellation) => Before(step, cancellation);
    public override Task AfterAsync(JoinStage step, CancellationToken cancellation) => After(step, cancellation);
}

/// <summary>A host against the shared database, with helpers that send the messages a request would send.</summary>
public sealed class JoinHost(string connection, JoinProbe probe) : WebApplicationFactory<Program>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseEnvironment("Development")
            .UseSetting("ConnectionStrings:Platform", connection)
            .UseSetting("Wolverine:Solo", "true")
            .UseSetting("Logging:LogLevel:Default", "Critical")
            .ConfigureTestServices(services => services.AddSingleton(probe).StopWithoutWaiting());

    public async Task Send(object message, RootOrganisationId? tenant = null)
    {
        using var scope = Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
        await (tenant is { } organisation ? bus.InvokeForTenantAsync(organisation.ToTenantId(), message, Cancel) : bus.InvokeAsync(message, Cancel));
    }

    public async Task<MembershipDecision> Decide(AddMember command)
    {
        using var scope = Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeForTenantAsync<MembershipDecision>(
            command.Organisation.ToTenantId(), command, Cancel);
    }

    public async Task<ProvisionOrganisation> Provision(string name)
    {
        var request = ProvisioningRequest.Create(Guid.NewGuid(), IdentityId.New(), name, "Ada", StorageChoice.Shared);
        await Send(new StartProvisioning(request));
        await ProgramTests.Provisioned(Services, request.Id);
        return request.Command();
    }

    public async Task<MembershipJoin> Start(ProvisionOrganisation root, IdentityId identity, MembershipId inviter, string name = "Ben")
    {
        var join = MembershipJoin.Create(root.Organisation, root.Name, MembershipId.New(), identity, inviter, name);
        await Send(new StartJoin(join));
        return join;
    }

    /// <summary>Adds a second administrator, whose authority the test can take away.</summary>
    public async Task<MembershipId> Administrator(ProvisionOrganisation root)
    {
        var join = await Start(root, IdentityId.New(), root.FounderMembership, "Nadia");
        await Ended(join, JoinStatus.Completed);
        await Grant(root, join.Membership);
        return join.Membership;
    }

    /// <summary>Gives a member the authority to delegate across the organisation, and returns the grant.</summary>
    public async Task<GrantId> Grant(ProvisionOrganisation root, MembershipId member)
    {
        var grant = GrantId.New();
        await Send(new GrantAccess(root.Organisation, root.FounderMembership, member, grant, RoleCatalogue.Administrator.Id,
            AccessScope.Subtree(root.RootUnit)), root.Organisation);
        return grant;
    }

    public Task RevokeGrant(ProvisionOrganisation root, MembershipId member, GrantId grant) =>
        Send(new RevokeAccess(root.Organisation, root.FounderMembership, member, grant), root.Organisation);

    public Task Revoke(ProvisionOrganisation root, MembershipId member) =>
        Send(new RevokeMembership(root.Organisation, root.FounderMembership, member), root.Organisation);

    public async Task<MembershipJoin> Ended(MembershipJoin join, JoinStatus expected)
    {
        MembershipJoin? record = null;
        await Until(async () =>
        {
            await using var session = Services.GetRequiredService<IControlPlaneStore>().QuerySession();
            record = await session.LoadAsync<MembershipJoin>(join.Id, Cancel);
            return record!.Status == expected;
        }, () => $"The join is {record?.Status} ({record?.Failure}) and not {expected}.");
        return record!;
    }

    public async Task<IdentityMembership?> Link(MembershipJoin join)
    {
        await using var session = Services.GetRequiredService<IControlPlaneStore>().QuerySession();
        return await session.LoadAsync<IdentityMembership>(IdentityMembership.KeyOf(new(join.Identity), join.Root), Cancel);
    }

    public async Task<MemberAccess?> Member(MembershipJoin join)
    {
        await using var session = Services.GetRequiredService<IDocumentStore>().QuerySession(join.Root.ToTenantId());
        return await session.LoadAsync<MemberAccess>(join.Membership, Cancel);
    }

    /// <summary>Checks that the join ended with one usable membership that holds the identity's place.</summary>
    public async Task AssertJoined(MembershipJoin join)
    {
        await Ended(join, JoinStatus.Completed);
        var link = (await Link(join))!;
        Assert.Equal((join.Membership, true, false), (link.Membership, link.Confirmed, link.Ended));
        Assert.True(await Member(join) is { Linked: true, Ended: false });
    }

    public static async Task Until(Func<Task<bool>> condition, Func<string> message)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, message());
            await Task.Delay(50, Cancel);
        }
    }
}

[Verifies(typeof(JoiningSaga), nameof(JoiningSaga.Start)), Verifies(typeof(JoiningSaga), nameof(JoiningSaga.Handle)), Verifies(typeof(JoiningSaga), nameof(JoiningSaga.Configure))]
[Verifies(typeof(JoinStepHandler), nameof(JoinStepHandler.Handle))]
[Trait("Category", "slow")]
public class JoiningRecoveryTests(RecoveryDatabase database) : IClassFixture<RecoveryDatabase>
{
    private string Connection => database.Postgres.GetConnectionString();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AHostThatStopsAfterTheReservationFinishesOrReleasesItOnRestart(bool inviterLosesAuthority)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var probe = new ScriptedJoinProbe();
        ProvisionOrganisation root;
        MembershipJoin join;
        await using (var first = new JoinHost(Connection, probe))
        {
            root = await first.Provision("Restart Joins");
            var inviter = await first.Administrator(root);
            probe.Before = async (step, cancellation) =>
            {
                if (step != JoinStage.MembershipStarted) return;
                reached.TrySetResult();
                await Task.Delay(Timeout.Infinite, cancellation);
            };
            join = await first.Start(root, IdentityId.New(), inviter);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
            Assert.True(await first.Link(join) is { Confirmed: false, Ended: false });
            Assert.Null(await first.Member(join));
            if (inviterLosesAuthority) await first.Revoke(root, inviter);
        }

        await using var second = new JoinHost(Connection, new JoinProbe());
        if (!inviterLosesAuthority)
        {
            await second.AssertJoined(join);
            return;
        }
        var rejected = await second.Ended(join, JoinStatus.Rejected);
        Assert.Contains("can't add members any more", rejected.Failure);
        Assert.True(await second.Link(join) is { Confirmed: false, Ended: true });
        Assert.Null(await second.Member(join));
        // The pair is free, so an invitation from somebody else works.
        await second.AssertJoined(await second.Start(root, new(join.Identity), root.FounderMembership));
    }

    [Fact]
    public async Task ACommittedMembershipIsKeptWhenItsReplyIsLostAndTheInviterLosesAuthority()
    {
        var probe = new ScriptedJoinProbe();
        await using var host = new JoinHost(Connection, probe);
        var root = await host.Provision("Unknown Outcome");
        var inviter = await host.Administrator(root);
        var lost = 0;
        probe.After = async (step, _) =>
        {
            if (step != JoinStage.MembershipStarted || Interlocked.Exchange(ref lost, 1) == 1) return;
            await host.Revoke(root, inviter);
            throw new Npgsql.NpgsqlException("The connection closed after the commit.");
        };
        await host.AssertJoined(await host.Start(root, IdentityId.New(), inviter));
        Assert.Equal(1, lost);
    }

    [Fact]
    public async Task AStepThatRunsOutOfRetriesKeepsTheReservationUntilTheJoinResumes()
    {
        var failing = true;
        var probe = new ScriptedJoinProbe();
        await using var host = new JoinHost(Connection, probe);
        var root = await host.Provision("Stalled Joins");
        probe.Before = (step, _) => step == JoinStage.MembershipStarted && failing
            ? throw new Npgsql.NpgsqlException("The database is unavailable.") : Task.CompletedTask;
        var join = await host.Start(root, IdentityId.New(), root.FounderMembership);

        var stalled = await host.Ended(join, JoinStatus.Stalled);
        Assert.Equal(ProvisioningSaga.PausedReason, stalled.Failure);
        Assert.True(await host.Link(join) is { Confirmed: false, Ended: false });

        failing = false;
        await host.Send(new ResumeJoin(join.Id));
        await host.AssertJoined(join);
    }

    [Fact]
    public async Task LateMessagesOfAnOldJoinLeaveANewerJoinAlone()
    {
        await using var host = new JoinHost(Connection, new JoinProbe());
        var root = await host.Provision("Late Replies");
        var identity = IdentityId.New();
        var old = await host.Start(root, identity, root.FounderMembership);
        await host.AssertJoined(old);
        await host.Revoke(root, old.Membership);
        await JoinHost.Until(async () => await host.Link(old) is { Ended: true }, () => "The link didn't end.");
        var newer = await host.Start(root, identity, root.FounderMembership);
        await host.AssertJoined(newer);

        async Task SendLateMessages()
        {
            for (var stage = JoinStage.IdentityReserved; stage <= JoinStage.MembershipConfirmed; stage++)
            {
                await host.Send(new JoinStepCompleted(old.Id, stage, old.Organisation, old.Identity));
                await host.Send(new JoinStepRejected(old.Id, stage, old.Organisation, old.Identity, "Late."));
                await host.Send(JoinProgress.NextStep(stage - 1, old)!);
            }
            await host.Send(new EndIdentityMembership(identity, root.Organisation, old.Membership));
            await host.Send(new ResumeJoin(old.Id));
        }
        await SendLateMessages();
        await host.AssertJoined(newer);

        // The same messages reserve nothing once the newer membership has ended too.
        await host.Revoke(root, newer.Membership);
        await JoinHost.Until(async () => await host.Link(newer) is { Ended: true }, () => "The link didn't end.");
        await SendLateMessages();
        Assert.True(await host.Link(newer) is { Ended: true });
        await host.AssertJoined(await host.Start(root, identity, root.FounderMembership));
    }

    [Fact]
    public async Task ANewInvitationWorksBeforeTheControlPlaneHearsOfTheRevocation()
    {
        await using var host = new JoinHost(Connection, new JoinProbe());
        var root = await host.Provision("Quick Rejoin");
        var identity = IdentityId.New();
        var old = await host.Start(root, identity, root.FounderMembership);
        await host.AssertJoined(old);
        // Only the tenant's fact exists. The message that ends the link never arrives.
        await using (var session = host.Services.GetRequiredService<IDocumentStore>().LightweightSession(root.Organisation.ToTenantId()))
        {
            session.Events.Append(old.Id, new MembershipRevoked(old.Membership, root.FounderMembership, DateTimeOffset.UtcNow));
            await session.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        await host.AssertJoined(await host.Start(root, identity, root.FounderMembership));
    }

    [Fact]
    public async Task ARefusedMembershipNeverStartsWhenItsCommandArrivesAgain()
    {
        await using var host = new JoinHost(Connection, new JoinProbe());
        var root = await host.Provision("Late Start");
        var helper = await host.Start(root, IdentityId.New(), root.FounderMembership, "Nadia");
        await host.AssertJoined(helper);
        await host.RevokeGrant(root, helper.Membership, await host.Grant(root, helper.Membership));

        var identity = IdentityId.New();
        var old = await host.Start(root, identity, helper.Membership);
        await host.Ended(old, JoinStatus.Rejected);
        Assert.Null(await host.Member(old));
        var newer = await host.Start(root, identity, root.FounderMembership);
        await host.AssertJoined(newer);

        // The inviter could add members again, but the tenant has already refused this membership.
        await host.Grant(root, helper.Membership);
        await host.Send(JoinProgress.NextStep(JoinStage.IdentityReserved, old)!);
        await host.AssertJoined(newer);
        Assert.Null(await host.Member(old));
    }

    [Fact]
    [Verifies(typeof(AddMemberHandler), nameof(AddMemberHandler.Handle))]
    public async Task CompetingDeliveriesOfOneCommandConvergeOnOneAnswer()
    {
        await using var host = new JoinHost(Connection, new JoinProbe());
        var root = await host.Provision("Competing Starts");
        var helper = await host.Start(root, IdentityId.New(), root.FounderMembership, "Nadia");
        await host.AssertJoined(helper);
        for (var round = 0; round < 10; round++)
        {
            // The inviter loses their authority while eight copies of the command run.
            var grant = await host.Grant(root, helper.Membership);
            var join = MembershipJoin.Create(root.Organisation, root.Name, MembershipId.New(), IdentityId.New(), helper.Membership, "Ben");
            var command = ((StartMembership)JoinProgress.NextStep(JoinStage.IdentityReserved, join)!).Command;
            var copies = Enumerable.Range(0, 8).Select(copy => Task.Run(async () =>
            {
                await Task.Delay(copy * 2, TestContext.Current.CancellationToken);
                try { return await host.Decide(command); }
                catch (Exception ex) when (Collision.Is(ex)) { return await host.Decide(command); }
            })).ToArray();
            await host.RevokeGrant(root, helper.Membership, grant);
            var answers = await Task.WhenAll(copies);
            var answer = Assert.Single(answers.Distinct());
            Assert.Equal(answer.Started, await host.Member(join) is not null);
        }
    }
}
