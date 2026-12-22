using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Workforce;
using Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Web;

/// <summary>Everything the organisation page shows to one member. The page renders controls from the capabilities.</summary>
public record OrganisationOverview(
    OrganisationChart Chart,
    MemberAccess Actor,
    MemberEntry[] Members,
    OrganisationUnitId[] ManageableUnits,
    OrganisationUnitId[] WritableUnits,
    OrganisationUnitId[] DelegableUnits,
    WorkerPage Workers,
    bool CanEndMemberships,
    bool CanAudit)
{
    public bool CanDelegate => DelegableUnits.Length > 0;
    public bool CanSetSignInPolicy => ManageableUnits.Contains(Chart.Root.Id);
}

public record GetOrganisationOverview(RootOrganisationId Organisation, MembershipId Actor, int Page = 1);

/// <summary>
/// The member list reads the inline <see cref="MemberAccess"/> documents through <see cref="ReadMemberDirectory"/>,
/// which keeps only the members and grants inside the actor's delegation scope.
/// Authorisation never reads these documents: it reads each stream with FetchLatest.
/// </summary>
public static class GetOrganisationOverviewHandler
{
    public static async Task<OrganisationOverview> Handle(GetOrganisationOverview query,
        [ReadModel(nameof(GetOrganisationOverview.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(GetOrganisationOverview.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow();
        var members = await session.QueryByPlanAsync(new ReadMemberDirectory(chart, actor, now), cancellation);
        var workers = await session.QueryByPlanAsync(new ReadWorkerPage(chart, actor, now, query.Page), cancellation);
        OrganisationUnitId[] Units(PermissionKey permission) => [.. AccessPolicy.PermittedUnits(actor, chart, permission, now)];
        return new(chart, actor, members,
            Units(PermissionKey.OrganisationManage), Units(PermissionKey.WorkforceWrite), Units(PermissionKey.AccessDelegate),
            workers, Delegation.CanEndMemberships(actor, chart, now), actor.HoldsAnywhere(PermissionKey.WorkforceAudit, now));
    }
}
