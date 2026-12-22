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
public record MemberAccess(MembershipId Id, IdentityId Identity, string DisplayName, Grant[] Grants, bool Linked = false, bool Ended = false) : IdentifiedBy<MembershipId>
{
    public MembershipId Membership => Id;

    public static MemberAccess Create(MembershipStarted e) =>
        new(e.Membership, e.Identity, e.DisplayName, []);

    public MemberAccess Apply(MembershipLinked e) => this with { Linked = true };

    public MemberAccess Apply(AccessGranted e) =>
        this with { Grants = [.. Grants, new(e.Grant, e.Role, e.Scope, e.Period, e.GrantedBy, false)] };

    public MemberAccess Apply(AccessRevoked e) =>
        this with
        {
            Grants = [.. Grants.Select(grant => grant.Id == e.Grant
                ? grant with { Revoked = true, Period = grant.Period.EndAt(e.At) }
                : grant)],
        };

    /// <summary>Ends every grant too, so that each check that reads grants denies a revoked member without a rule of its own.</summary>
    public MemberAccess Apply(MembershipRevoked e) =>
        this with
        {
            Ended = true,
            Grants = [.. Grants.Select(grant => grant.Revoked ? grant : grant with { Revoked = true, Period = grant.Period.EndAt(e.At) })],
        };

    /// <summary>The units of every grant, revoked or not. Queries use it to find members within a scope.</summary>
    public Guid[] GrantUnits => [.. Grants.Select(grant => grant.Scope.Unit.Value).Distinct()];

    /// <summary>
    /// When the member's last grant that isn't revoked ends: <see cref="DateTimeOffset.MaxValue"/> when one has no
    /// planned end, and <see cref="DateTimeOffset.MinValue"/> when there is none. A member has no live grant exactly
    /// when this is at or before now, so queries can find members who are waiting for access.
    /// </summary>
    public DateTimeOffset LiveUntil => Grants.Where(grant => !grant.Revoked)
        .Select(grant => grant.Period.Until ?? DateTimeOffset.MaxValue)
        .DefaultIfEmpty(DateTimeOffset.MinValue).Max();

    public Grant? FindGrant(GrantId id) => Array.Find(Grants, grant => grant.Id == id);

    /// <summary>Whether any active grant includes the permission. Endpoints use this coarse check before loading a resource.</summary>
    public bool HoldsAnywhere(PermissionKey permission, DateTimeOffset now) =>
        Grants.Any(grant => grant.IsActive(now) && grant.Allows(permission));
}
