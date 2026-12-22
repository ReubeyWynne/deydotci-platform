using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Marten;

namespace Deydotci.Platform.Access;

public record MemberGrant(Grant Grant, bool Revocable);

/// <summary>One member as a delegate sees them: only the grants inside the delegate's scope.</summary>
public record MemberEntry(MembershipId Membership, string DisplayName, MemberGrant[] Grants);

/// <summary>
/// The members that one delegate may see and grant to. A member whose identity link isn't confirmed yet, or whose membership has ended, never
/// appears. Otherwise a member appears when the delegate's scope covers at least
/// one of their grants, or when they hold no live grant at all and so are waiting for access. Grants outside the
/// delegate's scope never leave this type.
/// </summary>
public static class MemberDirectory
{
    public static MemberEntry[] Visible(MemberAccess actor, OrganisationChart chart, IEnumerable<MemberAccess> members, DateTimeOffset now)
    {
        var delegated = actor.Grants.Where(g => g.IsActive(now) && g.Allows(PermissionKey.AccessDelegate)).ToArray();
        if (delegated.Length == 0) return [];
        bool InScope(Grant grant) => delegated.Any(d => d.Scope.Covers(grant.Scope, chart));
        bool Live(Grant grant) => !grant.Revoked && (grant.Period.Until is null || grant.Period.Until > now);
        // The same rule as MemberAccess.LiveUntil, which ReadMemberDirectory filters on in PostgreSQL.

        return [.. members
            .Where(member => member.Id != actor.Id && member is { Linked: true, Ended: false })
            .Select(member => (member, grants: member.Grants.Where(InScope).ToArray()))
            .Where(m => m.grants.Length > 0 || !m.member.Grants.Any(Live))
            .OrderBy(m => m.member.DisplayName, StringComparer.CurrentCultureIgnoreCase).ThenBy(m => m.member.Id.Value)
            .Select(m => new MemberEntry(m.member.Membership, m.member.DisplayName,
                [.. m.grants.Select(grant => new MemberGrant(grant, Live(grant)))]))];
    }
}

/// <summary>
/// Loads the members that a delegate may see. The database returns a superset of <see cref="MemberDirectory.Visible"/>:
/// members with any grant, revoked or not, on a unit that the delegate covers, and members with no live grant. <see cref="MemberDirectory.Visible"/> then removes the rest.
/// </summary>
public sealed record ReadMemberDirectory(OrganisationChart Chart, MemberAccess Actor, DateTimeOffset Now) : IQueryPlan<MemberEntry[]>
{
    public async Task<MemberEntry[]> Fetch(IQuerySession session, CancellationToken token)
    {
        var units = AccessPolicy.PermittedUnits(Actor, Chart, PermissionKey.AccessDelegate, Now).Select(u => u.Value).ToArray();
        if (units.Length == 0) return [];
        var candidates = await session.Query<MemberAccess>()
            .Where(member => member.Linked && !member.Ended && (member.GrantUnits.Any(unit => units.Contains(unit)) || member.LiveUntil <= Now))
            .ToListAsync(token);
        return MemberDirectory.Visible(Actor, Chart, candidates, Now);
    }
}
