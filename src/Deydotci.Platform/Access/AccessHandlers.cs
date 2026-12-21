using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Marten;
using Wolverine.Marten;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Access;

public record TargetMember(MemberAccess Access);

public static class GrantAccessHandler
{
    public static async Task<(AccessContext, TargetMember)> LoadAsync(GrantAccess command, IDocumentSession session, CancellationToken cancellation)
    {
        var context = await AccessContext.LoadAsync(session, command.Actor, cancellation);
        var target = await session.Events.FetchLatest<MemberAccess>(command.Member.Value, cancellation)
            ?? throw new InvalidCommandException("The member doesn't exist.");
        return (context, new(target));
    }

    [Emits(typeof(AccessGranted))]
    public static IMartenOp Handle(GrantAccess command, AccessContext context, TargetMember target, TimeProvider clock)
    {
        var granted = Delegation.Grant(command, context.Actor, context.Chart, target.Access, clock.GetUtcNow());
        return StreamAppend.After(target.Access.Id, target.Access.Version, granted);
    }
}

public static class RevokeAccessHandler
{
    public static Task<(AccessContext, TargetMember)> LoadAsync(RevokeAccess command, IDocumentSession session, CancellationToken cancellation) =>
        GrantAccessHandler.LoadAsync(new GrantAccess(command.Actor, command.Member, command.Grant, default, default), session, cancellation);

    [Emits(typeof(AccessRevoked))]
    public static IMartenOp Handle(RevokeAccess command, AccessContext context, TargetMember target, TimeProvider clock)
    {
        var revoked = Delegation.Revoke(command, context.Actor, context.Chart, target.Access, clock.GetUtcNow());
        return StreamAppend.After(target.Access.Id, target.Access.Version, revoked);
    }
}

public static class AddMemberHandler
{
    public static async Task<(AccessContext, IdentityAccount?)> LoadAsync(AddMember command, IDocumentSession session, CancellationToken cancellation) =>
        (await AccessContext.LoadAsync(session, command.Actor, cancellation),
         await session.LoadAsync<IdentityAccount>(command.Identity.Value, cancellation));

    [Emits(typeof(MembershipStarted))]
    public static IEnumerable<IMartenOp> Handle(AddMember command, AccessContext context, IdentityAccount? identity, TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        if (!context.Actor.HoldsAnywhere(Permissions.AccessDelegate, now))
            throw new AccessDeniedException($"{context.Actor.DisplayName} can't add members.");
        var name = command.DisplayName.Trim();
        if (name.Length is 0 or > 80)
            throw new InvalidCommandException("A display name must have 1 to 80 characters.");
        if (identity?.In(context.Chart.Organisation) is not null)
            throw new InvalidCommandException("The identity is already a member.");

        identity ??= new IdentityAccount(command.Identity.Value, name, []);
        yield return MartenOps.StartStream<MemberAccess>(command.Membership.Value,
            new MembershipStarted(command.Membership, command.Identity, name, context.Actor.Membership, now));
        yield return MartenOps.Store(identity.Join(context.Chart.Organisation, command.Membership, context.Chart.Name));
    }
}
