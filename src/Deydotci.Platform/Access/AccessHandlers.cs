using Deydotci.Platform.Identity;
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
    /// A retry with the same membership finds the link and the stream, and changes nothing. A new identity also gets
    /// its account. An existing account is never rewritten.
    /// </summary>
    [Emits(typeof(MembershipStarted))]
    public static IEnumerable<IMartenOp> Handle(AddMember command,
        [ReadModel(nameof(AddMember.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(AddMember.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [Entity(nameof(AddMember.Identity), Required = false)] IdentityAccount? account,
        [Entity(nameof(AddMember.IdentityLink), Required = false)] IdentityMembership? link,
        TimeProvider clock)
    {
        var started = Delegation.AddMember(command, actor, clock.GetUtcNow());
        if (IdentityMembership.DecideJoin(link, command.Identity, chart.Organisation, command.Membership, chart.Name) is not { } join)
            yield break;
        yield return MartenOps.StartStream<MemberAccess>(command.Membership.Value, started);
        if (account is null) yield return MartenOps.Insert(new IdentityAccount(command.Identity.Value, started.DisplayName));
        yield return MartenOps.Insert(join);
    }
}
