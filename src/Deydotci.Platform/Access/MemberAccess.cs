using JasperFx.Events.Aggregation;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

public record Grant(GrantId Id, RoleId Role, AccessScope Scope, EffectivePeriod Period, MembershipId? GrantedBy, bool Revoked)
{
    public bool IsActive(DateTimeOffset now) => !Revoked && Period.Contains(now);

    public bool Allows(PermissionKey permission) => RoleCatalogue.Find(Role)?.Includes(permission) == true;
}

/// <summary>
/// One member's grants within one root organisation. Marten builds it from the membership's stream,
/// and authorisation always reads it with <c>FetchLatest</c>, so a revoked grant stops applying at once.
/// </summary>
public record MemberAccess(MembershipId Id, IdentityId Identity, string DisplayName, Grant[] Grants) : IdentifiedBy<MembershipId>
{
    public MembershipId Membership => Id;

    public static MemberAccess Create(MembershipStarted e) =>
        new(e.Membership, e.Identity, e.DisplayName, []);

    public MemberAccess Apply(AccessGranted e) =>
        this with { Grants = [.. Grants, new(e.Grant, e.Role, e.Scope, e.Period, e.GrantedBy, false)] };

    public MemberAccess Apply(AccessRevoked e) =>
        this with
        {
            Grants = [.. Grants.Select(grant => grant.Id == e.Grant
                ? grant with { Revoked = true, Period = grant.Period.EndAt(e.At) }
                : grant)],
        };

    /// <summary>The units of the grants that aren't revoked. Queries use it to find members within a scope.</summary>
    public Guid[] GrantUnits => [.. Grants.Where(grant => !grant.Revoked).Select(grant => grant.Scope.Unit.Value).Distinct()];

    public Grant? FindGrant(GrantId id) => Array.Find(Grants, grant => grant.Id == id);

    /// <summary>Whether any active grant includes the permission. Endpoints use this coarse check before loading a resource.</summary>
    public bool HoldsAnywhere(PermissionKey permission, DateTimeOffset now) =>
        Grants.Any(grant => grant.IsActive(now) && grant.Allows(permission));
}
