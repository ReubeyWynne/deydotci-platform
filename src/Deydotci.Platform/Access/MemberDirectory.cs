using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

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
    /// <summary>Whether a name, a role or a unit contains the term. It reads only the grants that the delegate sees.</summary>
    public static bool Matches(MemberEntry member, OrganisationChart chart, string term)
    {
        bool Contains(string text) => text.Contains(term, StringComparison.OrdinalIgnoreCase);
        return Contains(member.DisplayName) || member.Grants.Any(entry =>
            Contains(RoleCatalogue.Find(entry.Grant.Role)?.Name ?? "") || Contains(entry.Grant.Scope.Describe(chart)));
    }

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

/// <summary>One page of the members that the actor may see and that match the search, with the total across every page.</summary>
public record ListMembers(RootOrganisationId Organisation, MembershipId Actor, int Page = 1, int PageSize = 25, string? Search = null);

public record MemberPage(MemberEntry[] Rows, int Page, int PageSize, int Total)
{
    public int PageCount => Math.Max(1, (Total + PageSize - 1) / PageSize);
}

/// <summary>
/// Reads the inline <see cref="MemberAccess"/> documents through <see cref="ReadMemberDirectory"/>. Authorisation never
/// reads these documents: it reads each stream with FetchLatest.
/// </summary>
public static class ListMembersHandler
{
    /// <remarks>
    /// The page is cut after the read, because <see cref="MemberDirectory.Visible"/> decides who appears and PostgreSQL
    /// knows only a superset.
    /// </remarks>
    public static async Task<MemberPage> Handle(ListMembers query,
        [ReadModel(nameof(ListMembers.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(ListMembers.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation)
    {
        var visible = await session.QueryByPlanAsync(new ReadMemberDirectory(chart, actor, clock.GetUtcNow()), cancellation);
        if (query.Search?.Trim() is { Length: > 0 } term) visible = [.. visible.Where(member => MemberDirectory.Matches(member, chart, term))];
        var size = Math.Clamp(query.PageSize, 1, 100);
        var page = Math.Clamp(query.Page, 1, Math.Max(1, (visible.Length + size - 1) / size));
        return new([.. visible.Skip((page - 1) * size).Take(size)], page, size, visible.Length);
    }
}
