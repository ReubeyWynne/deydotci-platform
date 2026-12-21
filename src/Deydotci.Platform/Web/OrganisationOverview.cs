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
    MemberAccess[] Members,
    OrganisationUnitId[] ManageableUnits,
    OrganisationUnitId[] WritableUnits,
    bool CanDelegate,
    WorkerPage Workers);

public record GetOrganisationOverview(RootOrganisationId Organisation, MembershipId Actor, int Page = 1);

/// <summary>
/// The member list reads the inline <see cref="MemberAccess"/> documents, which only display access.
/// Authorisation never reads them: it reads each stream through <see cref="AccessContext"/>.
/// </summary>
public static class GetOrganisationOverviewHandler
{
    public static async Task<OrganisationOverview> Handle(GetOrganisationOverview query,
        [ReadModel(nameof(GetOrganisationOverview.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(GetOrganisationOverview.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        IDocumentSession session, TimeProvider clock, CancellationToken cancellation)
    {
        var context = new AccessContext(chart, actor);
        var now = clock.GetUtcNow();
        var canDelegate = context.Actor.HoldsAnywhere(Permissions.AccessDelegate, now);
        MemberAccess[] members = canDelegate
            ? [.. (await session.Query<MemberAccess>().ToListAsync(cancellation)).OrderBy(m => m.DisplayName)]
            : [context.Actor];
        var workers = await ListWorkersHandler.Handle(new ListWorkers(query.Organisation, query.Actor, query.Page), chart, actor, session, clock, cancellation);
        return new(
            context.Chart,
            context.Actor,
            members,
            [.. AccessPolicy.PermittedUnits(context.Actor, context.Chart, Permissions.OrganisationManage, now)],
            [.. AccessPolicy.PermittedUnits(context.Actor, context.Chart, Permissions.WorkforceWrite, now)],
            canDelegate,
            workers);
    }
}
