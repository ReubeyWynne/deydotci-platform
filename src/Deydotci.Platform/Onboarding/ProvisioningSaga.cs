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
public record ProvisioningStepFailed([property: SagaIdentity] Guid Request, ProvisioningStage Stage, string Reason);

/// <summary>Pure decisions about how a provisioning saga advances.</summary>
public static class ProvisioningProgress
{
    /// <summary>
    /// The stage after a confirmation, or nothing when the saga should ignore it: a confirmation for another root or
    /// founder, a duplicate, or one that arrives before its prerequisite.
    /// </summary>
    public static ProvisioningStage? Advance(ProvisioningStage current, ProvisioningRequest request, ProvisioningStepCompleted confirmation)
    {
        if (confirmation.Request != request.Id || confirmation.Organisation != request.Organisation || confirmation.Founder != request.Founder)
            return null;
        return current < ProvisioningStage.MembershipConfirmed && confirmation.Stage == current + 1 ? confirmation.Stage : null;
    }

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
        if (stage != ProvisioningStage.MembershipConfirmed)
        {
            next.Add(ProvisioningProgress.NextStep(stage, Request, Placement.DatabaseId)!);
            return (MartenOps.Nothing(), MartenOps.Nothing(), next);
        }

        // Every prerequisite is confirmed for this root and founder, so the root can open.
        MarkCompleted();
        return (MartenOps.Store(Tenancy.Placement.Activate(Placement, clock.GetUtcNow())),
            MartenOps.Store(Request with { Status = ProvisioningStatus.Completed }), next);
    }

    /// <summary>The root stays inactive, so nobody sees the partial work. The request record says why.</summary>
    [MartenStore(typeof(IControlPlaneStore))]
    public IMartenOp Handle(ProvisioningStepFailed failure)
    {
        MarkCompleted();
        return MartenOps.Store(Request with { Status = ProvisioningStatus.Failed, Failure = failure.Reason });
    }

    /// <summary>A duplicate confirmation that arrives after completion changes nothing.</summary>
    public static void NotFound(ProvisioningStepCompleted confirmation) { }

    public static void NotFound(ProvisioningStepFailed failure) { }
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
    public static async Task<object> Handle(PrepareStorage step, TenantDatabases databases, ProvisioningProbe probe, CancellationToken cancellation)
    {
        await probe.BeforeAsync(ProvisioningStage.StoragePrepared, cancellation);
        await databases.PrepareAsync(new(step.Organisation), step.Storage, step.DatabaseId, cancellation);
        return new ProvisioningStepCompleted(step.Request, ProvisioningStage.StoragePrepared, step.Organisation, step.Founder);
    }

    public static async Task<object> Handle(CommitFoundingAccess step, IMessageBus bus, ProvisioningProbe probe, CancellationToken cancellation)
    {
        await probe.BeforeAsync(ProvisioningStage.FoundingAccessCommitted, cancellation);
        var command = step.Command;
        return await Confirm(step.Request, ProvisioningStage.FoundingAccessCommitted, command.Organisation.Value, command.Founder.Value, () =>
            Repeat(() => bus.InvokeForTenantAsync(command.Organisation.ToTenantId(), command, cancellation)));
    }

    public static async Task<object> Handle(LinkFounder step, IMessageBus bus, ProvisioningProbe probe, CancellationToken cancellation)
    {
        await probe.BeforeAsync(ProvisioningStage.IdentityLinked, cancellation);
        var join = step.Join;
        return await Confirm(step.Request, ProvisioningStage.IdentityLinked, join.Organisation.Value, join.Identity.Value, () =>
            Repeat(() => bus.InvokeAsync(join, cancellation)));
    }

    public static async Task<object> Handle(ConfirmFounderMembership step, IMessageBus bus, ProvisioningProbe probe, CancellationToken cancellation)
    {
        await probe.BeforeAsync(ProvisioningStage.MembershipConfirmed, cancellation);
        var organisation = new RootOrganisationId(step.Organisation);
        return await Confirm(step.Request, ProvisioningStage.MembershipConfirmed, step.Organisation, step.Founder, () =>
            bus.InvokeForTenantAsync(organisation.ToTenantId(), new ConfirmMembership(organisation, new(step.Membership)), cancellation));
    }

    /// <summary>A broken rule fails the saga. Any other exception reaches Wolverine's retries.</summary>
    private static async Task<object> Confirm(Guid request, ProvisioningStage stage, Guid organisation, Guid founder, Func<Task> work)
    {
        try
        {
            await work();
            return new ProvisioningStepCompleted(request, stage, organisation, founder);
        }
        catch (InvalidCommandException ex)
        {
            return new ProvisioningStepFailed(request, stage, ex.Message);
        }
    }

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
