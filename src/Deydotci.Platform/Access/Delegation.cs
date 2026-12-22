using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>
/// Pure decisions about who may change whose access. Wolverine loads the inputs and commits the result.
/// </summary>
public static class Delegation
{
    /// <summary>
    /// The actor needs <see cref="PermissionKey.AccessDelegate"/> and every permission of the role across the whole
    /// requested scope now, and for the whole requested period, so that delegation never widens access in space or time.
    /// A grant may start later than now but not earlier. An empty end inherits the end of the actor's own cover.
    /// A member can't grant access to themselves.
    /// </summary>
    public static AccessGranted Grant(GrantAccess command, MemberAccess actor, OrganisationChart chart, MemberAccess target, DateTimeOffset now)
    {
        var role = RoleCatalogue.Get(command.Role);
        if (!chart.Contains(command.Scope.Unit))
            throw new InvalidCommandException("The unit isn't in this organisation.");
        if (actor.Id == target.Id)
            throw new AccessDeniedException("A member can't grant access to themselves.");
        if (target.Ended)
            throw new InvalidCommandException("The membership has ended.");
        if (target.FindGrant(command.Grant) is not null)
            throw new InvalidCommandException("The grant already exists.");

        var from = command.From ?? now;
        if (from < now)
            throw new InvalidCommandException("A grant can't start in the past.");
        if (command.Until is { } requested && requested <= from)
            throw new InvalidCommandException("A grant must end after it starts.");

        DateTimeOffset? until = command.Until;
        foreach (var permission in role.Permissions.Prepend(PermissionKey.AccessDelegate).Distinct())
        {
            // The actor needs authority over the scope now, when they make the grant, as well as unbroken cover
            // for the whole period of the grant. Authority that starts later can't be used early.
            if (!CoverUntil(actor, chart, permission, command.Scope, now).Covered)
                throw new AccessDeniedException(
                    $"{actor.DisplayName} can't delegate {permission} on {command.Scope.Describe(chart)} now.");
            var cover = CoverUntil(actor, chart, permission, command.Scope, from);
            if (cover is { Covered: false } || (command.Until is { } end && cover.Until is { } coverEnd && end > coverEnd))
                throw new AccessDeniedException(
                    $"{actor.DisplayName} can't delegate {permission} on {command.Scope.Describe(chart)} for that period.");
            if (command.Until is null && cover.Until is { } limit && (until is null || limit < until))
                until = limit;
        }

        return new AccessGranted(target.Membership, command.Grant, role.Id, command.Scope,
            new EffectivePeriod(from, until), actor.Membership, now);
    }

    /// <summary>
    /// How long the member's grants cover the permission on the scope without a gap, starting at an instant.
    /// <c>Until</c> is null when the cover has no planned end.
    /// </summary>
    public static (bool Covered, DateTimeOffset? Until) CoverUntil(MemberAccess member, OrganisationChart chart,
        PermissionKey permission, AccessScope scope, DateTimeOffset start)
    {
        var periods = member.Grants
            .Where(g => !g.Revoked && g.Allows(permission) && g.Scope.Covers(scope, chart))
            .Select(g => g.Period)
            .ToArray();
        var cursor = start;
        var covered = false;
        while (true)
        {
            var containing = periods.Where(p => p.Contains(cursor)).ToArray();
            if (containing.Length == 0) return (covered, cursor);
            covered = true;
            if (containing.Any(p => p.Until is null)) return (true, null);
            cursor = containing.Max(p => p.Until!.Value);
        }
    }

    /// <summary>The actor needs <see cref="PermissionKey.AccessDelegate"/> across the whole scope of the grant.</summary>
    public static AccessRevoked Revoke(RevokeAccess command, MemberAccess actor, OrganisationChart chart, MemberAccess target, DateTimeOffset now)
    {
        var grant = target.FindGrant(command.Grant)
            ?? throw new InvalidCommandException("The grant doesn't exist.");
        if (grant.Revoked)
            throw new InvalidCommandException("The grant is already revoked.");
        var allowed = actor.Grants.Any(g => g.IsActive(now) && g.Allows(PermissionKey.AccessDelegate)
            && g.Scope.Covers(grant.Scope, chart));
        if (!allowed)
            throw new AccessDeniedException($"{actor.DisplayName} can't revoke access on {grant.Scope.Describe(chart)}.");
        return new AccessRevoked(target.Membership, grant.Id, actor.Membership, now);
    }

    /// <summary>Whether the member holds <see cref="PermissionKey.AccessDelegate"/> across the whole organisation now.</summary>
    public static bool CanEndMemberships(MemberAccess actor, OrganisationChart chart, DateTimeOffset now) =>
        actor.Grants.Any(g => g.IsActive(now) && g.Allows(PermissionKey.AccessDelegate)
            && g.Scope.Covers(AccessScope.Subtree(chart.Root.Id), chart));

    /// <summary>
    /// Ends a membership. A member can hold grants anywhere in the chart, so the actor needs
    /// <see cref="PermissionKey.AccessDelegate"/> across the whole organisation. A member can't end their own
    /// membership, so an organisation always keeps the administrator who acted. It returns nothing for a repeat.
    /// </summary>
    public static MembershipRevoked? RevokeMembership(MemberAccess actor, OrganisationChart chart, MemberAccess target, DateTimeOffset now)
    {
        if (!CanEndMemberships(actor, chart, now))
            throw new AccessDeniedException($"{actor.DisplayName} can't end memberships of {chart.Name}.");
        if (actor.Id == target.Id)
            throw new AccessDeniedException("A member can't end their own membership.");
        return target.Ended ? null : new MembershipRevoked(target.Membership, actor.Membership, now);
    }

    /// <summary>
    /// Decides whether a membership with no grants may start. Any delegate may add a member, because a new member sees
    /// nothing until someone grants access within their own scope. The first answer for a membership ID is final: a
    /// repeat returns it, whatever the actor's authority is by then.
    /// </summary>
    public static MembershipOutcome AddMember(AddMember command, MemberAccess actor, MemberAccess? existing, MembershipDecision? earlier, DateTimeOffset now)
    {
        MembershipDecision Answer(string? refusal) => new(command.Membership, refusal);
        // A founding membership has a stream and no decision, so the stream answers first. It is as final as a decision.
        if (existing is not null)
            return new(Answer(!existing.Ended && existing.Identity == command.Identity && existing.DisplayName == command.DisplayName.Trim()
                ? null : "The membership already exists."), IsNew: false);
        if (earlier is not null) return new(earlier, IsNew: false);
        if (!actor.HoldsAnywhere(PermissionKey.AccessDelegate, now))
            return new(Answer(MembershipDecision.InviterLostAuthority), IsNew: true);
        var name = DisplayName.Validate(command.DisplayName);
        return new(Answer(null), IsNew: true, new MembershipStarted(command.Membership, command.Identity, name, actor.Membership, now));
    }
}
