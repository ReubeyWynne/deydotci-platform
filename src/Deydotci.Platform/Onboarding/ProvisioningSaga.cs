using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using JasperFx;
using JasperFx.Events;
using Marten;
using Wolverine;
using Wolverine.Marten;
using Wolverine.Persistence.Sagas;

namespace Deydotci.Platform.Onboarding;

/// <summary>Where a provisioning saga is. Each stage names the step that has completed.</summary>
public enum ProvisioningStage
{
    Accepted,
    StoragePrepared,
    FoundingAccessCommitted,
    IdentityLinked,
    MembershipConfirmed,
}

/// <summary>Accepts a validated request and starts its saga.</summary>
public record StartProvisioning(ProvisioningRequest Request);

/// <summary>Creates the database when the root needs its own, adds it to the pool and assigns the tenant.</summary>
public record PrepareStorage(Guid Request, Guid Organisation, Guid Founder, StorageChoice Storage, string DatabaseId);

/// <summary>Writes the chart and the founding access in the root's tenant.</summary>
public record CommitFoundingAccess(Guid Request, ProvisionOrganisation Command);

/// <summary>Links the founder's identity to the founding membership, in the control plane.</summary>
public record LinkFounder(Guid Request, JoinOrganisation Join);

/// <summary>Marks the founding membership as linked, in the root's tenant.</summary>
public record ConfirmFounderMembership(Guid Request, Guid Organisation, Guid Founder, Guid Membership);

/// <summary>A step finished, or found its work already done. The saga advances only on the confirmation it waits for.</summary>
public record ProvisioningStepCompleted([property: SagaIdentity] Guid Request, ProvisioningStage Stage, Guid Organisation, Guid Founder);

/// <summary>A step met a rule that no retry can satisfy.</summary>
public record ProvisioningStepFailed([property: SagaIdentity] Guid Request, ProvisioningStage Stage, Guid Organisation, Guid Founder, string Reason);

/// <summary>
/// A step kept meeting a transient failure, such as an unavailable database, until its retries ran out. The request
/// can resume once the cause is gone.
/// </summary>
public record ProvisioningStepStalled([property: SagaIdentity] Guid Request, ProvisioningStage Stage, Guid Organisation, Guid Founder, string Reason);

/// <summary>
/// Sends the step that the saga waits for again, with the same IDs. The founder's retry button and the reconciler send
/// it. Each step is safe to repeat, so a resume of a saga that is still moving changes nothing.
/// </summary>
public record ResumeProvisioning([property: SagaIdentity] Guid Request);

/// <summary>The retries of a provisioning step that meets a transient failure, before the request is marked stalled.</summary>
public static class ProvisioningRetries
{
    public static readonly TimeSpan[] Cooldowns =
        [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2)];

    /// <summary>Wolverine counts the first try as attempt 1, so the last retry is this attempt.</summary>
    public static int LastAttempt => Cooldowns.Length + 1;
}

/// <summary>Pure decisions about how a provisioning saga advances.</summary>
public static class ProvisioningProgress
{
    /// <summary>
    /// The stage after a confirmation, or nothing when the saga should ignore it: a confirmation for another root or
    /// founder, a duplicate, or one that arrives before its prerequisite.
    /// </summary>
    public static ProvisioningStage? Advance(ProvisioningStage current, ProvisioningRequest request, ProvisioningStepCompleted confirmation) =>
        Expects(current, request, confirmation.Request, confirmation.Stage, confirmation.Organisation, confirmation.Founder)
            ? confirmation.Stage
            : null;

    /// <summary>
    /// Whether a failure ends the saga. Only a failure of the step that the saga waits for, for this root and founder,
    /// does. A stale failure from an earlier step, or a premature one from a later step, changes nothing.
    /// </summary>
    public static bool Fails(ProvisioningStage current, ProvisioningRequest request, ProvisioningStepFailed failure) =>
        Expects(current, request, failure.Request, failure.Stage, failure.Organisation, failure.Founder);

    /// <summary>Whether a stall concerns the step that the saga waits for. The same guard as for failures applies.</summary>
    public static bool Stalls(ProvisioningStage current, ProvisioningRequest request, ProvisioningStepStalled stall) =>
        Expects(current, request, stall.Request, stall.Stage, stall.Organisation, stall.Founder);

    /// <summary>Whether a step's reply is the one the saga waits for: the next stage, for this request, root and founder.</summary>
    private static bool Expects(ProvisioningStage current, ProvisioningRequest request, Guid id, ProvisioningStage stage,
        Guid organisation, Guid founder) =>
        id == request.Id && organisation == request.Organisation && founder == request.Founder
        && current < ProvisioningStage.MembershipConfirmed && stage == current + 1;

    /// <summary>The step that follows a stage, or nothing once the membership is confirmed and the root can activate.</summary>
    public static object? NextStep(ProvisioningStage stage, ProvisioningRequest request, string databaseId) => stage switch
    {
        ProvisioningStage.Accepted => new PrepareStorage(request.Id, request.Organisation, request.Founder, request.Storage, databaseId),
        ProvisioningStage.StoragePrepared => new CommitFoundingAccess(request.Id, request.Command()),
        ProvisioningStage.FoundingAccessCommitted => new LinkFounder(request.Id,
            new JoinOrganisation(new(request.Founder), request.FounderName, request.Root, new(request.FounderMembership), request.Name)),
        ProvisioningStage.IdentityLinked => new ConfirmFounderMembership(request.Id, request.Organisation, request.Founder, request.FounderMembership),
        _ => null,
    };
}

/// <summary>
/// Owns one provisioning request until its root is active. The saga, the request record, the placement and the first
/// step are stored in one control-plane transaction, and each step travels on a durable local queue. If the host stops
/// at any point, the next host finds the unfinished message and carries on without a second submission.
/// </summary>
// The store is named on each handler method rather than the class. Wolverine 7.2 applies a class attribute once for
// each method in a chain, and a chain with Handle and NotFound then declares the store's session factory twice.
public class ProvisioningSaga : Saga
{
    public Guid Id { get; set; }
    public ProvisioningRequest Request { get; set; } = null!;
    public OrganisationPlacement Placement { get; set; } = null!;
    public ProvisioningStage Stage { get; set; }
    public bool Stalled { get; set; }

    [MartenStore(typeof(IControlPlaneStore))]
    public static (ProvisioningSaga, IMartenOp, IMartenOp, PrepareStorage) Start(StartProvisioning command, TimeProvider clock)
    {
        var request = command.Request;
        var placement = Tenancy.Placement.Decide(null, request.Root, request.Name, request.Storage, clock.GetUtcNow());
        var saga = new ProvisioningSaga { Id = request.Id, Request = request, Placement = placement };
        return (saga, MartenOps.Insert(request), MartenOps.Insert(placement),
            (PrepareStorage)ProvisioningProgress.NextStep(ProvisioningStage.Accepted, request, placement.DatabaseId)!);
    }

    [MartenStore(typeof(IControlPlaneStore))]
    public (IMartenOp, IMartenOp, OutgoingMessages) Handle(ProvisioningStepCompleted confirmation, TimeProvider clock)
    {
        var next = new OutgoingMessages();
        if (ProvisioningProgress.Advance(Stage, Request, confirmation) is not { } stage) return (MartenOps.Nothing(), MartenOps.Nothing(), next);
        Stage = stage;
        IMartenOp resumed = Stalled ? MartenOps.Store(Request) : MartenOps.Nothing();
        Stalled = false;
        if (stage != ProvisioningStage.MembershipConfirmed)
        {
            next.Add(ProvisioningProgress.NextStep(stage, Request, Placement.DatabaseId)!);
            return (resumed, MartenOps.Nothing(), next);
        }

        // Every prerequisite is confirmed for this root and founder, so the root can open.
        MarkCompleted();
        return (MartenOps.Store(Tenancy.Placement.Activate(Placement, clock.GetUtcNow())),
            MartenOps.Store(Request with { Status = ProvisioningStatus.Completed }), next);
    }

    /// <summary>
    /// The root stays inactive, so nobody sees the partial work. The request record says why. Only a failure of the
    /// step that the saga waits for ends it.
    /// </summary>
    [MartenStore(typeof(IControlPlaneStore))]
    public IMartenOp Handle(ProvisioningStepFailed failure)
    {
        if (!ProvisioningProgress.Fails(Stage, Request, failure)) return MartenOps.Nothing();
        MarkCompleted();
        return MartenOps.Store(Request with { Status = ProvisioningStatus.Failed, Failure = failure.Reason });
    }

    /// <summary>
    /// The saga stays open and the root stays hidden. The request record shows a stalled status, which the founder's
    /// retry or the reconciler clears by resuming.
    /// </summary>
    [MartenStore(typeof(IControlPlaneStore))]
    public IMartenOp Handle(ProvisioningStepStalled stall)
    {
        if (!ProvisioningProgress.Stalls(Stage, Request, stall)) return MartenOps.Nothing();
        Stalled = true;
        return MartenOps.Store(Request with { Status = ProvisioningStatus.Stalled, Failure = stall.Reason });
    }

    /// <summary>Sends the awaited step again with the same IDs, and shows the request as in progress.</summary>
    [MartenStore(typeof(IControlPlaneStore))]
    public (IMartenOp, OutgoingMessages) Handle(ResumeProvisioning resume)
    {
        IMartenOp restored = Stalled ? MartenOps.Store(Request) : MartenOps.Nothing();
        Stalled = false;
        return (restored, new OutgoingMessages { ProvisioningProgress.NextStep(Stage, Request, Placement.DatabaseId)! });
    }

    /// <summary>A duplicate confirmation that arrives after completion changes nothing.</summary>
    public static void NotFound(ProvisioningStepCompleted confirmation) { }

    public static void NotFound(ProvisioningStepFailed failure) { }

    public static void NotFound(ProvisioningStepStalled stall) { }

    /// <summary>A resume of a saga that has ended changes nothing. The request record already shows the outcome.</summary>
    public static void NotFound(ResumeProvisioning resume) { }
}

/// <summary>Called before each step. Tests replace it to stop a host part of the way through.</summary>
public class ProvisioningProbe
{
    public virtual Task BeforeAsync(ProvisioningStage step, CancellationToken cancellation) => Task.CompletedTask;
}

/// <summary>
/// The I/O of each step. Each handler is safe to repeat, and confirms even when it finds its work already done,
/// so that a step that committed before a crash still confirms after the restart.
/// </summary>
public static class ProvisioningStepHandler
{
    public static Task<object> Handle(PrepareStorage step, TenantDatabases databases, ProvisioningProbe probe, Envelope envelope,
        CancellationToken cancellation) =>
        Confirm(envelope, step.Request, ProvisioningStage.StoragePrepared, step.Organisation, step.Founder, async () =>
        {
            await probe.BeforeAsync(ProvisioningStage.StoragePrepared, cancellation);
            await databases.PrepareAsync(new(step.Organisation), step.Storage, step.DatabaseId, cancellation);
        });

    public static Task<object> Handle(CommitFoundingAccess step, IMessageBus bus, ProvisioningProbe probe, Envelope envelope,
        CancellationToken cancellation)
    {
        var command = step.Command;
        return Confirm(envelope, step.Request, ProvisioningStage.FoundingAccessCommitted, command.Organisation.Value, command.Founder.Value, async () =>
        {
            await probe.BeforeAsync(ProvisioningStage.FoundingAccessCommitted, cancellation);
            await Repeat(() => bus.InvokeForTenantAsync(command.Organisation.ToTenantId(), command, cancellation));
        });
    }

    public static Task<object> Handle(LinkFounder step, IMessageBus bus, ProvisioningProbe probe, Envelope envelope,
        CancellationToken cancellation)
    {
        var join = step.Join;
        return Confirm(envelope, step.Request, ProvisioningStage.IdentityLinked, join.Organisation.Value, join.Identity.Value, async () =>
        {
            await probe.BeforeAsync(ProvisioningStage.IdentityLinked, cancellation);
            await Repeat(() => bus.InvokeAsync(join, cancellation));
        });
    }

    public static Task<object> Handle(ConfirmFounderMembership step, IMessageBus bus, ProvisioningProbe probe, Envelope envelope,
        CancellationToken cancellation)
    {
        var organisation = new RootOrganisationId(step.Organisation);
        return Confirm(envelope, step.Request, ProvisioningStage.MembershipConfirmed, step.Organisation, step.Founder, async () =>
        {
            await probe.BeforeAsync(ProvisioningStage.MembershipConfirmed, cancellation);
            await bus.InvokeForTenantAsync(organisation.ToTenantId(), new ConfirmMembership(organisation, new(step.Membership)), cancellation);
        });
    }

    /// <summary>
    /// Replies to the saga. A broken rule fails the saga. A transient database failure reaches Wolverine's retries, and
    /// on the last attempt it stalls the request instead of leaving it waiting with no visible outcome.
    /// </summary>
    private static async Task<object> Confirm(Envelope envelope, Guid request, ProvisioningStage stage, Guid organisation, Guid founder,
        Func<Task> work)
    {
        try
        {
            await work();
            return new ProvisioningStepCompleted(request, stage, organisation, founder);
        }
        catch (InvalidCommandException ex)
        {
            return new ProvisioningStepFailed(request, stage, organisation, founder, ex.Message);
        }
        catch (Exception ex) when (IsTransient(ex) && envelope.Attempts >= ProvisioningRetries.LastAttempt)
        {
            return new ProvisioningStepStalled(request, stage, organisation, founder, "The database was unavailable. Provisioning will try again.");
        }
    }

    private static bool IsTransient(Exception ex) => ex is Npgsql.NpgsqlException or TimeoutException
        || ex is AggregateException aggregate && aggregate.InnerExceptions.All(IsTransient);

    /// <summary>When a concurrent run committed first, running again finds that commit and changes nothing.</summary>
    private static async Task Repeat(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex) when (ex is ExistingStreamIdCollisionException or DocumentAlreadyExistsException)
        {
            await work();
        }
    }
}
