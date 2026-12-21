using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Workforce;
using Marten;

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

public record GetOrganisationOverview(MembershipId Actor, int Page = 1);

/// <summary>
/// The member list reads the inline <see cref="MemberAccess"/> documents, which only display access.
/// Authorisation never reads them: it reads each stream through <see cref="AccessContext"/>.
/// </summary>
public static class GetOrganisationOverviewHandler
{
    public static Task<AccessContext> LoadAsync(GetOrganisationOverview query, IDocumentSession session, CancellationToken cancellation) =>
        AccessContext.LoadAsync(session, query.Actor, cancellation);

    public static async Task<OrganisationOverview> Handle(GetOrganisationOverview query, AccessContext context,
        IDocumentSession session, TimeProvider clock, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow();
        var canDelegate = context.Actor.HoldsAnywhere(Permissions.AccessDelegate, now);
        MemberAccess[] members = canDelegate
            ? [.. (await session.Query<MemberAccess>().ToListAsync(cancellation)).OrderBy(m => m.DisplayName)]
            : [context.Actor];
        var workers = await ListWorkersHandler.Handle(new ListWorkers(query.Actor, query.Page), context, session, clock, cancellation);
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
