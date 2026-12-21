using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>An identity became a member of a root organisation. The founding member has no grantor.</summary>
public record MembershipStarted(MembershipId Membership, IdentityId Identity, string DisplayName, MembershipId? AddedBy, DateTimeOffset At);

/// <summary>A member received a role within a scope for a period.</summary>
public record AccessGranted(MembershipId Membership, GrantId Grant, RoleId Role, AccessScope Scope, EffectivePeriod Period, MembershipId? GrantedBy, DateTimeOffset At);

/// <summary>A grant stopped applying at the given instant.</summary>
public record AccessRevoked(MembershipId Membership, GrantId Grant, MembershipId RevokedBy, DateTimeOffset At);
