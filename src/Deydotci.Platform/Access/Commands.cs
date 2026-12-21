using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>Adds an identity to the organisation with no grants. The caller generates both IDs once.</summary>
public record AddMember(RootOrganisationId Organisation, MembershipId Actor, MembershipId Membership, IdentityId Identity, string DisplayName)
{
    /// <summary>The key of the identity's link to this organisation, which the handler loads to keep the join idempotent.</summary>
    public Guid IdentityLink => IdentityMembership.KeyOf(Identity, Organisation);
}

/// <summary>Grants a role within a scope. The caller generates the grant ID once, so a retry can't grant twice.</summary>
public record GrantAccess(RootOrganisationId Organisation, MembershipId Actor, MembershipId Member, GrantId Grant, RoleId Role,
    AccessScope Scope, DateTimeOffset? From = null, DateTimeOffset? Until = null);

public record RevokeAccess(RootOrganisationId Organisation, MembershipId Actor, MembershipId Member, GrantId Grant);
