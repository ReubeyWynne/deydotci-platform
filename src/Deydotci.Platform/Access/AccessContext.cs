using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>
/// The authoritative inputs for one access check: the chart and the acting member. Handlers receive both through
/// <c>[ReadModel]</c>, which reads each stream with <c>FetchLatest</c> rather than a directory projection, so a
/// revoked or expired grant can't apply.
/// </summary>
public record AccessContext(OrganisationChart Chart, MemberAccess Actor)
{
    public AccessDecision Decide(PermissionKey permission, OrganisationUnitId target, DateTimeOffset now) =>
        AccessPolicy.Decide(Actor, Chart, permission, target, now);
}
