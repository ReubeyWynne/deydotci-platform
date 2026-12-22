using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>An identity became a member of a root organisation. The founding member has no grantor.</summary>
public record MembershipStarted(MembershipId Membership, IdentityId Identity, string DisplayName, MembershipId? AddedBy, DateTimeOffset At);

/// <summary>The member's identity link was confirmed, so the member can sign in and appears to delegates.</summary>
public record MembershipLinked(MembershipId Membership, DateTimeOffset At);

/// <summary>The membership ended, and every grant that it held ended with it.</summary>
public record MembershipRevoked(MembershipId Membership, MembershipId RevokedBy, DateTimeOffset At);

/// <summary>A member received a role within a scope for a period.</summary>
public record AccessGranted(MembershipId Membership, GrantId Grant, RoleId Role, AccessScope Scope, EffectivePeriod Period, MembershipId? GrantedBy, DateTimeOffset At);

/// <summary>A grant stopped applying at the given instant.</summary>
public record AccessRevoked(MembershipId Membership, GrantId Grant, MembershipId RevokedBy, DateTimeOffset At);
