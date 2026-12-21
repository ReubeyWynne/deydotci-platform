using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>Adds an identity to the organisation with no grants. The caller generates both IDs once.</summary>
public record AddMember(MembershipId Actor, MembershipId Membership, IdentityId Identity, string DisplayName);

/// <summary>Grants a role within a scope. The caller generates the grant ID once, so a retry can't grant twice.</summary>
public record GrantAccess(MembershipId Actor, MembershipId Member, GrantId Grant, RoleId Role, AccessScope Scope,
    DateTimeOffset? From = null, DateTimeOffset? Until = null);

public record RevokeAccess(MembershipId Actor, MembershipId Member, GrantId Grant);
