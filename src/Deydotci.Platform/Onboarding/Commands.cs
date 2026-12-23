using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Onboarding;

/// <summary>
/// Creates a root organisation's chart, its founding member and the founder's administrator grant in one
/// transaction in the organisation's tenant. The caller generates every ID once and reuses them on a retry, so a
/// retry can't duplicate anything. <see cref="ProvisioningSaga"/> runs it after preparing the storage and before
/// linking the founder. The organisation accepts sign-ins through <paramref name="Provider"/>, which its founder used.
/// </summary>
public record ProvisionOrganisation(
    RootOrganisationId Organisation,
    OrganisationUnitId RootUnit,
    string Name,
    IdentityId Founder,
    string FounderName,
    MembershipId FounderMembership,
    GrantId FounderGrant,
    string? Provider = null);

/// <summary>
/// Changes which sign-ins the organisation accepts. <paramref name="Session"/> holds the actor's own sign-ins, which
/// must meet the new policy. <paramref name="Linked"/> holds the providers that are linked to the actor's account.
/// </summary>
public record SetSignInPolicy(RootOrganisationId Organisation, MembershipId Actor, string[] Providers, int? MaxAgeMinutes,
    SessionAuthentication[] Session, string[] Linked);

public record AddUnit(RootOrganisationId Organisation, MembershipId Actor, OrganisationUnitId Unit, OrganisationUnitId Parent, string Name);

/// <summary>Adds a legal entity that can employ people. It needs authority over the whole organisation.</summary>
public record AddEmployer(RootOrganisationId Organisation, MembershipId Actor, EmployerId Employer, string Name);
