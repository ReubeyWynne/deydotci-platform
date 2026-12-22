using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Organisations;

/// <summary>A root organisation exists, with one root unit at the top of its chart.</summary>
public record OrganisationProvisioned(RootOrganisationId Organisation, string Name, OrganisationUnitId RootUnit, DateTimeOffset At);

/// <summary>A unit joined the chart beneath an existing unit.</summary>
public record UnitAdded(OrganisationUnitId Unit, OrganisationUnitId Parent, string Name, DateTimeOffset At);

/// <summary>A legal entity of the organisation can employ people.</summary>
public record EmployerAdded(EmployerId Employer, string Name, DateTimeOffset At);

/// <summary>The organisation changed which sign-ins it accepts. An empty provider list accepts every provider.</summary>
public record SignInPolicyChanged(string[] Providers, int? MaxAgeMinutes, DateTimeOffset At);
