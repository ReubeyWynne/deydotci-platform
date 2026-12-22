using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>Adds an identity to the organisation with no grants. The caller generates both IDs once.</summary>
public record AddMember(RootOrganisationId Organisation, MembershipId Actor, MembershipId Membership, IdentityId Identity, string DisplayName);

/// <summary>Grants a role within a scope. The caller generates the grant ID once, so a retry can't grant twice.</summary>
public record GrantAccess(RootOrganisationId Organisation, MembershipId Actor, MembershipId Member, GrantId Grant, RoleId Role,
    AccessScope Scope, DateTimeOffset? From = null, DateTimeOffset? Until = null);

public record RevokeAccess(RootOrganisationId Organisation, MembershipId Actor, MembershipId Member, GrantId Grant);

/// <summary>Ends one membership of this organisation. The identity and its other memberships stay as they are.</summary>
public record RevokeMembership(RootOrganisationId Organisation, MembershipId Actor, MembershipId Member);

/// <summary>Marks a membership as linked once the Identity module has confirmed its identity link.</summary>
public record ConfirmMembership(RootOrganisationId Organisation, MembershipId Membership);
