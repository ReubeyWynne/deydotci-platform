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
    /// Starts the membership stream. A retry with the same IDs finds the stream and changes nothing. The caller then
    /// links the identity through the Identity module, which owns identities.
    /// </summary>
    [Emits(typeof(MembershipStarted))]
    public static IMartenOp Handle(AddMember command,
        [ReadModel(nameof(AddMember.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(AddMember.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [ReadModel(nameof(AddMember.Membership), Required = false)] MemberAccess? existing,
        TimeProvider clock) =>
        Delegation.AddMember(command, actor, existing, clock.GetUtcNow()) is { } started
            ? MartenOps.StartStream<MemberAccess>(command.Membership.Value, started)
            : MartenOps.Nothing();
}

public static class ConfirmMembershipHandler
{
    /// <summary>Appends the fact once. A repeat finds the membership linked and appends nothing.</summary>
    public static Events Handle(ConfirmMembership command,
        [WriteModel(nameof(ConfirmMembership.Membership), OnMissing = OnMissing.ThrowException)] MemberAccess member,
        TimeProvider clock) =>
        member.Linked ? [] : [new MembershipLinked(member.Membership, clock.GetUtcNow())];
}
