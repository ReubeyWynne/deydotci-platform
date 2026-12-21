using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>
/// Pure decisions about who may change whose access. Wolverine loads the inputs and commits the result.
/// </summary>
public static class Delegation
{
    /// <summary>
    /// The actor needs <see cref="Permissions.AccessDelegate"/> across the whole requested scope, and must hold every
    /// permission of the role across that scope too, so that delegation never widens access. A member can't grant
    /// access to themselves.
    /// </summary>
    public static AccessGranted Grant(GrantAccess command, MemberAccess actor, OrganisationChart chart, MemberAccess target, DateTimeOffset now)
    {
        var role = RoleCatalogue.Get(command.Role);
        if (!chart.Contains(command.Scope.Unit))
            throw new InvalidCommandException("The unit isn't in this organisation.");
        if (actor.Id == target.Id)
            throw new AccessDeniedException("A member can't grant access to themselves.");
        if (target.FindGrant(command.Grant) is not null)
            throw new InvalidCommandException("The grant already exists.");

        foreach (var permission in role.Permissions.Prepend(Permissions.AccessDelegate).Distinct())
        {
            var covered = actor.Grants.Any(grant => grant.IsActive(now) && grant.Allows(permission)
                && grant.Scope.Covers(command.Scope, chart));
            if (!covered)
                throw new AccessDeniedException(
                    $"{actor.DisplayName} can't delegate {permission} on {command.Scope.Describe(chart)}.");
        }

        var period = new EffectivePeriod(command.From ?? now, command.Until);
        return new AccessGranted(target.Membership, command.Grant, role.Id, command.Scope, period, actor.Membership, now);
    }

    /// <summary>The actor needs <see cref="Permissions.AccessDelegate"/> across the whole scope of the grant.</summary>
    public static AccessRevoked Revoke(RevokeAccess command, MemberAccess actor, OrganisationChart chart, MemberAccess target, DateTimeOffset now)
    {
        var grant = target.FindGrant(command.Grant)
            ?? throw new InvalidCommandException("The grant doesn't exist.");
        if (grant.Revoked)
            throw new InvalidCommandException("The grant is already revoked.");
        var allowed = actor.Grants.Any(g => g.IsActive(now) && g.Allows(Permissions.AccessDelegate)
            && g.Scope.Covers(grant.Scope, chart));
        if (!allowed)
            throw new AccessDeniedException($"{actor.DisplayName} can't revoke access on {grant.Scope.Describe(chart)}.");
        return new AccessRevoked(target.Membership, grant.Id, actor.Membership, now);
    }
}
