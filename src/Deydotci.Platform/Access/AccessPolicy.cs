using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>The outcome of one access check, with the grant and the path through the chart that explain it.</summary>
public record AccessDecision(bool Allowed, PermissionKey Permission, OrganisationUnitId Target, GrantId? Grant, string Explanation)
{
    public void ThrowIfDenied()
    {
        if (!Allowed) throw new AccessDeniedException(Explanation);
    }
}

/// <summary>
/// The one decision policy that ASP.NET Core endpoints, Wolverine handlers and queries share.
/// Grants are additive and deny by default. A grant applies only while it is active and only within its scope.
/// </summary>
public static class AccessPolicy
{
    public static AccessDecision Decide(MemberAccess member, OrganisationChart chart, PermissionKey permission, OrganisationUnitId target, DateTimeOffset now)
    {
        if (!chart.Contains(target))
            return new(false, permission, target, null, "The unit isn't in this organisation.");

        var grant = member.Grants
            .Where(g => g.IsActive(now) && g.Allows(permission) && g.Scope.Covers(target, chart))
            .OrderBy(g => g.Scope.Unit == target ? 0 : 1)
            .FirstOrDefault();
        if (grant is null)
            return new(false, permission, target, null,
                $"{member.DisplayName} has no active grant of {permission} that covers {chart.Find(target)!.Name}.");

        var path = chart.PathToRoot(target)
            .TakeWhile(unit => unit.Id != grant.Scope.Unit)
            .Append(chart.Find(grant.Scope.Unit)!)
            .Reverse()
            .Select(unit => unit.Name);
        var role = RoleCatalogue.Find(grant.Role)?.Name ?? grant.Role.Value;
        return new(true, permission, target, grant.Id,
            $"{role} on {grant.Scope.Describe(chart)}, through {string.Join(" › ", path)}.");
    }

    /// <summary>
    /// The units in which the member holds the permission now. Queries filter by this set before they page,
    /// count or export, so that nothing outside it reaches the caller.
    /// </summary>
    public static IReadOnlySet<OrganisationUnitId> PermittedUnits(MemberAccess member, OrganisationChart chart, PermissionKey permission, DateTimeOffset now)
    {
        var grants = member.Grants.Where(g => g.IsActive(now) && g.Allows(permission)).ToArray();
        return chart.Units
            .Where(unit => grants.Any(grant => grant.Scope.Covers(unit.Id, chart)))
            .Select(unit => unit.Id)
            .ToHashSet();
    }
}
