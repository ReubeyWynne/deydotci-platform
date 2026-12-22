using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Onboarding;

/// <summary>
/// Creates a root organisation's chart, its founding member and the founder's administrator grant in one
/// transaction in the organisation's tenant. The caller generates every ID once and reuses them on a retry, so a
/// retry can't duplicate anything. <see cref="ProvisioningSaga"/> runs it after preparing the storage and before
/// linking the founder.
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
