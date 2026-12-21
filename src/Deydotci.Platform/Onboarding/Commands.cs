using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Onboarding;

/// <summary>
/// Creates a root organisation, its founding member and the founder's administrator grant in one transaction.
/// The caller generates every ID once and reuses them on a retry, so a retry can't duplicate anything.
/// </summary>
public record ProvisionOrganisation(
    RootOrganisationId Organisation,
    OrganisationUnitId RootUnit,
    string Name,
    IdentityId Founder,
    string FounderName,
    MembershipId FounderMembership,
    GrantId FounderGrant);

public record AddUnit(RootOrganisationId Organisation, MembershipId Actor, OrganisationUnitId Unit, OrganisationUnitId Parent, string Name);
