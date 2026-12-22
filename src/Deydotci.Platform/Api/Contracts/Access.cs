using System.Text.Json.Serialization;

namespace Deydotci.Platform.Api.Contracts;

[JsonConverter(typeof(NamesOnly<GrantStatus>))]
public enum GrantStatus { Active, Scheduled, Expired, Revoked }

/// <summary>One grant in words. <see cref="Revocable"/> says whether the viewer can revoke it.</summary>
public sealed record GrantView(string Id, string Role, string Scope, DateTimeOffset? Until, GrantStatus Status, bool Revocable);

public sealed record MemberView(string Id, string DisplayName, GrantView[] Grants);

public sealed record RoleView(string Id, string Name);

/// <summary>
/// One page of the members within the viewer's scope, with what the viewer can do. <see cref="CanInvite"/> is false
/// when nobody could accept an invitation, because no provider is registered.
/// </summary>
public sealed record MembersView(OrganisationContext Context, MemberView[] Rows, Paging Paging, UnitView[] DelegableUnits, RoleView[] Roles,
    bool CanEndMemberships, bool CanInvite, bool CanAddDirectly);

public sealed record InviteMember(string Name);

/// <summary>The invitation's secret. The API can't return it again, because it keeps only a hash.</summary>
public sealed record InvitationIssued(OrganisationContext Context, string Name, string Secret, int ValidDays);

/// <summary>Adds an identity that only the development sign-in can open. The client chooses both IDs once.</summary>
public sealed record AddDevelopmentMember(string Membership, string Identity, string Name);

/// <summary>
/// Grants a role on a unit, and on everything beneath it unless <see cref="ThisUnitOnly"/>. The client chooses the grant
/// ID once, so a retry can't grant twice. Access runs from the start of <see cref="From"/> to the start of
/// <see cref="Until"/>, in UTC. No start means now, and no end takes the limit of the grantor's own authority.
/// </summary>
public sealed record GrantRole(string Grant, string Role, string Unit, bool ThisUnitOnly, DateOnly? From, DateOnly? Until);
