namespace Deydotci.Platform.Api.Contracts;

/// <summary>
/// The organisation as every page of it shows it: its name, who is looking, and which areas they can open. The
/// API still checks each request.
/// </summary>
public sealed record OrganisationContext(string Id, string Name, string SignedInAs, bool CanDelegate, bool CanAudit, bool CanReadTime);

/// <summary>An active organisation that the signed-in identity can switch to.</summary>
public sealed record OrganisationLink(string Id, string Name);

/// <summary>
/// The first of the caller's other organisations that match a search, by name. <see cref="More"/> says that others match
/// too, so a client asks for a longer search instead of showing every one.
/// </summary>
public sealed record OrganisationMatches(OrganisationContext Context, OrganisationLink[] Rows, bool More);

/// <summary>A unit in tree order, with its depth below the root.</summary>
public sealed record UnitView(string Id, string Name, int Depth);

/// <summary>A legal entity of the organisation that employs people.</summary>
public sealed record EmployerView(string Id, string Name);

/// <summary><see cref="ManageableUnits"/> are the units that the member can add a unit under.</summary>
public sealed record OrganisationView(OrganisationContext Context, GrantView[] YourGrants, UnitView[] Units, UnitView[] ManageableUnits,
    EmployerView[] Employers, bool CanAddEmployers, SignInPolicyView? SignInPolicy);

/// <summary>
/// The policy, for a member who can change it. <see cref="Available"/> holds the providers that the organisation accepts
/// and the ones that are linked to the member's account. <see cref="Providers"/> is empty while nobody has chosen.
/// </summary>
public sealed record SignInPolicyView(string[] Providers, int? MaxAgeMinutes, ProviderView[] Available);

public sealed record AddUnit(string Parent, string Name);

public sealed record AddEmployer(string Name);

public sealed record SetSignInPolicy(string[] Providers, int? MaxAgeMinutes);
