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
    [Emits(typeof(MembershipStarted))]
    public static IEnumerable<IMartenOp> Handle(AddMember command,
        [ReadModel(nameof(AddMember.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(AddMember.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [Entity(nameof(AddMember.Identity), Required = false)] IdentityAccount? identity,
        TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        if (!actor.HoldsAnywhere(Permissions.AccessDelegate, now))
            throw new AccessDeniedException($"{actor.DisplayName} can't add members.");
        var name = command.DisplayName.Trim();
        if (name.Length is 0 or > 80)
            throw new InvalidCommandException("A display name must have 1 to 80 characters.");
        if (identity?.In(chart.Organisation) is not null)
            throw new InvalidCommandException("The identity is already a member.");

        identity ??= new IdentityAccount(command.Identity.Value, name, []);
        yield return MartenOps.StartStream<MemberAccess>(command.Membership.Value,
            new MembershipStarted(command.Membership, command.Identity, name, actor.Membership, now));
        yield return MartenOps.Store(identity.Join(chart.Organisation, command.Membership, chart.Name));
    }
}
