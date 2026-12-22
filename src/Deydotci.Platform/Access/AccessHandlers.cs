using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Access;

// Wolverine loads every input from the attributes on the Handle parameters. [ReadModel] reads a stream with
// FetchLatest. [WriteModel] loads a stream for writing and appends the returned event at the version it read,
// so a concurrent change fails at commit. A missing actor or organisation throws instead of being dropped.

public static class GrantAccessHandler
{
    public static AccessGranted Handle(GrantAccess command,
        [ReadModel(nameof(GrantAccess.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(GrantAccess.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [WriteModel(nameof(GrantAccess.Member), OnMissing = OnMissing.ThrowException)] MemberAccess target,
        TimeProvider clock) =>
        Delegation.Grant(command, actor, chart, target, clock.GetUtcNow());
}

public static class RevokeAccessHandler
{
    public static AccessRevoked Handle(RevokeAccess command,
        [ReadModel(nameof(RevokeAccess.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(RevokeAccess.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [WriteModel(nameof(RevokeAccess.Member), OnMissing = OnMissing.ThrowException)] MemberAccess target,
        TimeProvider clock) =>
        Delegation.Revoke(command, actor, chart, target, clock.GetUtcNow());
}

public static class AddMemberHandler
{
    /// <summary>
    /// Starts the membership stream or refuses it, and records the answer in the same transaction. It returns a refusal
    /// instead of throwing it, because an exception would roll the record back. The caller then links the identity
    /// through the Identity module, which owns identities.
    /// </summary>
    [Emits(typeof(MembershipStarted))]
    public static (MembershipDecision, IEnumerable<IMartenOp>) Handle(AddMember command,
        [ReadModel(nameof(AddMember.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [ReadModel(nameof(AddMember.Membership), Required = false)] MemberAccess? existing,
        [Entity(nameof(AddMember.Membership), Required = false)] MembershipDecision? earlier,
        TimeProvider clock)
    {
        var (decision, isNew, fact) = Delegation.AddMember(command, actor, existing, earlier, clock.GetUtcNow());
        List<IMartenOp> changes = [];
        if (isNew) changes.Add(MartenOps.Insert(decision));
        if (fact is not null) changes.Add(MartenOps.StartStream<MemberAccess>(command.Membership.Value, fact));
        return (decision, changes);
    }
}

public static class ConfirmMembershipHandler
{
    /// <summary>Appends the fact once. A repeat finds the membership linked and appends nothing.</summary>
    public static Events Handle(ConfirmMembership command,
        [WriteModel(nameof(ConfirmMembership.Membership), OnMissing = OnMissing.ThrowException)] MemberAccess member,
        TimeProvider clock) =>
        member.Linked ? [] : [new MembershipLinked(member.Membership, clock.GetUtcNow())];
}
