using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Marten;

namespace Deydotci.Platform.Access;

/// <summary>The authoritative inputs for one access check: the chart and the acting member, read from their streams.</summary>
public record AccessContext(OrganisationChart Chart, MemberAccess Actor)
{
    /// <summary>
    /// Reads both aggregates with <c>FetchLatest</c>, never from a directory projection, so that a revoked or expired
    /// grant can't apply. An actor who isn't a member of the session's tenant is denied.
    /// </summary>
    public static async Task<AccessContext> LoadAsync(IDocumentSession session, MembershipId actor, CancellationToken cancellation)
    {
        var organisation = TenantOf(session);
        var chart = await session.Events.FetchLatest<OrganisationChart>(organisation.Value, cancellation)
            ?? throw new AccessDeniedException("The organisation doesn't exist.");
        var member = await session.Events.FetchLatest<MemberAccess>(actor.Value, cancellation)
            ?? throw new AccessDeniedException("The actor isn't a member of this organisation.");
        return new(chart, member);
    }

    public static RootOrganisationId TenantOf(IQuerySession session) =>
        Guid.TryParseExact(session.TenantId, "N", out var id)
            ? new(id)
            : throw new InvalidOperationException("Open the session for a root organisation's tenant.");

    public AccessDecision Decide(string permission, OrganisationUnitId target, DateTimeOffset now) =>
        AccessPolicy.Decide(Actor, Chart, permission, target, now);
}
