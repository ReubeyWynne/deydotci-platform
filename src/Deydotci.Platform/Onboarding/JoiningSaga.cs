using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using JasperFx;
using JasperFx.Events;
using Marten;
using Wolverine;
using Wolverine.ErrorHandling;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.Sagas;
using Wolverine.Runtime.Handlers;

namespace Deydotci.Platform.Onboarding;

public enum JoinStatus
{
    Joining,
    /// <summary>A step ran out of retries on a transient failure. A resume continues with the same IDs.</summary>
    Stalled,
    Completed,
    Rejected,
}

/// <summary>
/// One identity's join to one organisation, keyed by the membership that it creates. The record stays after the join
/// ends, so accepting the same invitation again finds the outcome instead of starting another join.
/// </summary>
public record MembershipJoin(Guid Id, Guid Organisation, string OrganisationName, Guid Identity, Guid Inviter, string DisplayName,
    JoinStatus Status = JoinStatus.Joining, string? Failure = null)
{
    /// <summary>Checks the name with the same rule as the tenant, so a rejected form stores nothing.</summary>
    public static MembershipJoin Create(RootOrganisationId organisation, string organisationName, MembershipId membership, IdentityId identity,
        MembershipId inviter, string displayName) =>
        new(membership.Value, organisation.Value, organisationName, identity.Value, inviter.Value, Shared.DisplayName.Validate(displayName));

    public RootOrganisationId Root => new(Organisation);
    public MembershipId Membership => new(Id);

    /// <summary>Whether another submission repeats this join: the same membership for the same identity and name.</summary>
    public bool IsRetryOf(MembershipJoin other) =>
        (other.Id, other.Organisation, other.Identity, other.DisplayName) == (Id, Organisation, Identity, DisplayName);
}

/// <summary>Where a join is. Each stage names the step that has completed.</summary>
public enum JoinStage
{
    Accepted,
    IdentityReserved,
    MembershipStarted,
    IdentityLinked,
    MembershipConfirmed,
}

/// <summary>Starts the saga for a join that has no record yet.</summary>
public record StartJoin(MembershipJoin Join);

/// <summary>Claims the identity and organisation pair in the control plane, before the tenant changes.</summary>
public record ReserveIdentity(Guid Join, ReserveMembership Command);

/// <summary>Starts the membership in the tenant, with the inviter as the actor.</summary>
public record StartMembership(Guid Join, AddMember Command);

/// <summary>Confirms the identity's link in the control plane.</summary>
public record LinkMember(Guid Join, JoinOrganisation Command);

/// <summary>Marks the membership as linked, in the tenant.</summary>
public record ConfirmMember(Guid Join, IdentityId Identity, ConfirmMembership Command);

/// <summary>A step finished, or found its work already done. The saga advances only on the confirmation it waits for.</summary>
public record JoinStepCompleted([property: SagaIdentity] Guid Join, JoinStage Stage, Guid Organisation, Guid Identity);

/// <summary>A step met a rule that no retry can satisfy.</summary>
public record JoinStepRejected([property: SagaIdentity] Guid Join, JoinStage Stage, Guid Organisation, Guid Identity, string Reason)
{
    /// <summary>The key of the identity's link, which the saga releases together with its own end.</summary>
    public Guid Link => IdentityMembership.KeyOf(new(Identity), new(Organisation));
}

/// <summary>Sends the step that the saga waits for again, with the same IDs.</summary>
public record ResumeJoin([property: SagaIdentity] Guid Join);

/// <summary>Pure decisions about how a join advances.</summary>
public static class JoinProgress
{
    /// <summary>
    /// Whether a reply concerns the step that the saga waits for, for this join, organisation and identity. A
    /// duplicate, a late reply and an early one all change nothing.
    /// </summary>
    public static bool Expects(JoinStage current, MembershipJoin join, Guid id, JoinStage stage, Guid organisation, Guid identity) =>
        id == join.Id && organisation == join.Organisation && identity == join.Identity
        && current < JoinStage.MembershipConfirmed && stage == current + 1;

    /// <summary>
    /// Whether a rejection may release the reservation. Once the membership exists in the tenant, the reservation
    /// belongs to it, and only a revocation ends it.
    /// </summary>
    public static bool ReleasesReservation(JoinStage current) => current < JoinStage.MembershipStarted;

    /// <summary>The step that follows a stage, or nothing once the membership is confirmed.</summary>
    public static object? NextStep(JoinStage stage, MembershipJoin join) => stage switch
    {
        JoinStage.Accepted => new ReserveIdentity(join.Id, new(new(join.Identity), join.Root, join.Membership, join.OrganisationName)),
        JoinStage.IdentityReserved => new StartMembership(join.Id,
            new(join.Root, new(join.Inviter), join.Membership, new(join.Identity), join.DisplayName)),
        JoinStage.MembershipStarted => new LinkMember(join.Id,
            new(new(join.Identity), join.DisplayName, join.Root, join.Membership, join.OrganisationName)),
        JoinStage.IdentityLinked => new ConfirmMember(join.Id, new(join.Identity), new(join.Root, join.Membership)),
        _ => null,
    };
}

/// <summary>
/// Owns one join until the membership is usable or definitively rejected. The saga, its record and its first step
/// commit in one control-plane transaction, and each step travels on a durable local queue. A closed browser or a
/// stopped host therefore can't leave a reservation that nobody finishes or releases.
/// </summary>
// As in ProvisioningSaga, the store is named on each handler method, and IRevisioned stops two racing replies from
// both moving the saga.
public class JoiningSaga : Saga, IRevisioned
{
    /// <summary>The loser of a race reloads the saga and the link, and decides again.</summary>
    public static void Configure(HandlerChain chain) =>
        chain.OnException<ConcurrencyException>().RetryWithCooldown(ProvisioningRetries.ConflictCooldowns);

    public Guid Id { get; set; }
    public MembershipJoin Join { get; set; } = null!;
    public JoinStage Stage { get; set; }
    public bool Stalled { get; set; }

    /// <remarks>The first step names the saga ID itself, for the reason that <see cref="ProvisioningSaga.Start"/> gives.</remarks>
    [MartenStore(typeof(IControlPlaneStore))]
    public static (JoiningSaga, IMartenOp, DeliveryMessage<ReserveIdentity>) Start(StartJoin command)
    {
        var join = command.Join;
        return (new JoiningSaga { Id = join.Id, Join = join }, MartenOps.Insert(join),
            ((ReserveIdentity)JoinProgress.NextStep(JoinStage.Accepted, join)!)
                .WithDeliveryOptions(new DeliveryOptions { SagaId = join.Id.ToString() }));
    }

    [MartenStore(typeof(IControlPlaneStore))]
    public (IMartenOp, OutgoingMessages) Handle(JoinStepCompleted reply)
    {
        var next = new OutgoingMessages();
        if (!JoinProgress.Expects(Stage, Join, reply.Join, reply.Stage, reply.Organisation, reply.Identity)) return (MartenOps.Nothing(), next);
        Stage = reply.Stage;
        var resumed = Stalled;
        Stalled = false;
        if (JoinProgress.NextStep(Stage, Join) is { } step)
        {
            next.Add(step);
            return (resumed ? MartenOps.Store(Join) : MartenOps.Nothing(), next);
        }
        MarkCompleted();
        return (MartenOps.Store(Join with { Status = JoinStatus.Completed }), next);
    }

    /// <summary>
    /// Ends the join. A rejection before the membership exists also releases this join's own reservation, in the same
    /// transaction, so that a new invitation can use the pair.
    /// </summary>
    [MartenStore(typeof(IControlPlaneStore))]
    public (IMartenOp, IMartenOp) Handle(JoinStepRejected reply,
        [Entity(nameof(JoinStepRejected.Link), Required = false)] IdentityMembership? link)
    {
        if (!JoinProgress.Expects(Stage, Join, reply.Join, reply.Stage, reply.Organisation, reply.Identity))
            return (MartenOps.Nothing(), MartenOps.Nothing());
        var released = JoinProgress.ReleasesReservation(Stage) ? IdentityMembership.DecideRelease(link, Join.Membership) : null;
        MarkCompleted();
        return (released is null ? MartenOps.Nothing() : MartenOps.Store(released),
            MartenOps.Store(Join with { Status = JoinStatus.Rejected, Failure = reply.Reason }));
    }

    // A step that runs out of retries has an unknown outcome, so a fault releases nothing. A resume runs the step
    // again, and the step finds out what its earlier attempts committed.
    [MartenStore(typeof(IControlPlaneStore))]
    public IMartenOp Handle(Fault<ReserveIdentity> fault) =>
        Pause(fault.Message.Join, JoinStage.IdentityReserved, fault.Message.Command.Organisation, fault.Message.Command.Identity);

    [MartenStore(typeof(IControlPlaneStore))]
    public IMartenOp Handle(Fault<StartMembership> fault) =>
        Pause(fault.Message.Join, JoinStage.MembershipStarted, fault.Message.Command.Organisation, fault.Message.Command.Identity);

    [MartenStore(typeof(IControlPlaneStore))]
    public IMartenOp Handle(Fault<LinkMember> fault) =>
        Pause(fault.Message.Join, JoinStage.IdentityLinked, fault.Message.Command.Organisation, fault.Message.Command.Identity);

    [MartenStore(typeof(IControlPlaneStore))]
    public IMartenOp Handle(Fault<ConfirmMember> fault) =>
        Pause(fault.Message.Join, JoinStage.MembershipConfirmed, fault.Message.Command.Organisation, fault.Message.Identity);

    private IMartenOp Pause(Guid join, JoinStage stage, RootOrganisationId organisation, IdentityId identity)
    {
        if (!JoinProgress.Expects(Stage, Join, join, stage, organisation.Value, identity.Value)) return MartenOps.Nothing();
        Stalled = true;
        return MartenOps.Store(Join with { Status = JoinStatus.Stalled, Failure = ProvisioningSaga.PausedReason });
    }

    [MartenStore(typeof(IControlPlaneStore))]
    public (IMartenOp, OutgoingMessages) Handle(ResumeJoin resume)
    {
        IMartenOp restored = Stalled ? MartenOps.Store(Join) : MartenOps.Nothing();
        Stalled = false;
        return (restored, new OutgoingMessages { JoinProgress.NextStep(Stage, Join)! });
    }

    // A reply or a resume that arrives after the join has ended changes nothing. The record already shows the outcome.
    public static void NotFound(JoinStepCompleted reply) { }

    public static void NotFound(JoinStepRejected reply) { }

    public static void NotFound(Fault<ReserveIdentity> fault) { }

    public static void NotFound(Fault<StartMembership> fault) { }

    public static void NotFound(Fault<LinkMember> fault) { }

    public static void NotFound(Fault<ConfirmMember> fault) { }

    public static void NotFound(ResumeJoin resume) { }
}

/// <summary>Called around each step of a join. Tests replace it to stop or fail a host part of the way through.</summary>
public class JoinProbe
{
    public virtual Task BeforeAsync(JoinStage step, CancellationToken cancellation) => Task.CompletedTask;

    /// <summary>Runs after the step's work has committed and before its reply is stored.</summary>
    public virtual Task AfterAsync(JoinStage step, CancellationToken cancellation) => Task.CompletedTask;
}

/// <summary>The I/O of each step. Each one is safe to repeat, and confirms when it finds its work already done.</summary>
public static class JoinStepHandler
{
    public static Task<object> Handle(ReserveIdentity step, IMessageBus bus, IControlPlaneStore control, IDocumentStore tenants, JoinProbe probe,
        CancellationToken cancellation) =>
        Reply(step.Join, JoinStage.IdentityReserved, step.Command.Organisation, step.Command.Identity, probe, async () =>
        {
            try
            {
                await Repeat(() => bus.InvokeAsync(step.Command, cancellation));
            }
            catch (InvalidCommandException)
            {
                // The tenant may have revoked the membership that holds the pair, while the message that ends its link
                // is still on its way. Ending the link here gives the same result.
                if (await RevokedHolderAsync(step.Command, control, tenants, cancellation) is not { } revoked) throw;
                await Repeat(() => bus.InvokeAsync(revoked, cancellation));
                await Repeat(() => bus.InvokeAsync(step.Command, cancellation));
            }
        }, cancellation);

    /// <summary>
    /// A rejection is final only when the membership doesn't exist. An earlier attempt may have committed it without
    /// confirming, and the inviter may have lost their authority since, so the tenant's stream decides.
    /// </summary>
    public static Task<object> Handle(StartMembership step, IMessageBus bus, IDocumentStore tenants, JoinProbe probe, CancellationToken cancellation) =>
        Reply(step.Join, JoinStage.MembershipStarted, step.Command.Organisation, step.Command.Identity, probe, async () =>
        {
            try
            {
                await Repeat(() => bus.InvokeForTenantAsync(step.Command.Organisation.ToTenantId(), step.Command, cancellation));
            }
            catch (Exception ex) when (ex is AccessDeniedException or InvalidCommandException)
            {
                var member = await MemberAsync(tenants, step.Command.Organisation, step.Command.Membership, cancellation);
                if (member is not { Ended: false } || member.Identity != step.Command.Identity) throw;
            }
        }, cancellation);

    public static Task<object> Handle(LinkMember step, IMessageBus bus, JoinProbe probe, CancellationToken cancellation) =>
        Reply(step.Join, JoinStage.IdentityLinked, step.Command.Organisation, step.Command.Identity, probe,
            () => Repeat(() => bus.InvokeAsync(step.Command, cancellation)), cancellation);

    public static Task<object> Handle(ConfirmMember step, IMessageBus bus, JoinProbe probe, CancellationToken cancellation) =>
        Reply(step.Join, JoinStage.MembershipConfirmed, step.Command.Organisation, step.Identity, probe,
            () => Repeat(() => bus.InvokeForTenantAsync(step.Command.Organisation.ToTenantId(), step.Command, cancellation)), cancellation);

    private static async Task<object> Reply(Guid join, JoinStage stage, RootOrganisationId organisation, IdentityId identity, JoinProbe probe,
        Func<Task> work, CancellationToken cancellation)
    {
        try
        {
            await probe.BeforeAsync(stage, cancellation);
            await work();
            await probe.AfterAsync(stage, cancellation);
            return new JoinStepCompleted(join, stage, organisation.Value, identity.Value);
        }
        catch (InvalidCommandException ex)
        {
            return new JoinStepRejected(join, stage, organisation.Value, identity.Value, ex.Message);
        }
        catch (AccessDeniedException)
        {
            return new JoinStepRejected(join, stage, organisation.Value, identity.Value,
                "The person who invited you can't add members any more. Ask for a new invitation.");
        }
    }

    /// <summary>When a concurrent run committed first, running again decides against what it wrote.</summary>
    private static async Task Repeat(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (Collision.Is(ex))
        {
            await work();
        }
    }

    private static async Task<EndIdentityMembership?> RevokedHolderAsync(ReserveMembership command, IControlPlaneStore control,
        IDocumentStore tenants, CancellationToken cancellation)
    {
        await using var session = control.QuerySession();
        var link = await session.LoadAsync<IdentityMembership>(command.Link, cancellation);
        if (link is null or { Ended: true } || link.Membership == command.Membership) return null;
        return await MemberAsync(tenants, command.Organisation, link.Membership, cancellation) is { Ended: true }
            ? new EndIdentityMembership(command.Identity, command.Organisation, link.Membership)
            : null;
    }

    private static async Task<MemberAccess?> MemberAsync(IDocumentStore tenants, RootOrganisationId organisation, MembershipId membership,
        CancellationToken cancellation)
    {
        await using var tenant = tenants.LightweightSession(organisation.ToTenantId());
        return await tenant.Events.FetchLatest<MemberAccess>(membership.Value, cancellation);
    }
}
