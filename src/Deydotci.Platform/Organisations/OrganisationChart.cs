using System.Text.Json.Serialization;
using JasperFx.Events.Aggregation;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Organisations;

public record OrganisationUnit(OrganisationUnitId Id, OrganisationUnitId? Parent, string Name);

/// <summary>
/// A legal entity that employs people. It has no place among the units, because one employer can staff several units and
/// one unit can hold people from several employers.
/// </summary>
public record Employer(EmployerId Id, string Name);

/// <summary>
/// The operational units and the employers of one root organisation. Marten builds it from the organisation's stream.
/// Each unit has one parent. Ownership between employers, positions and effective-dated restructures come later.
/// </summary>
public record OrganisationChart(RootOrganisationId Id, string Name, OrganisationUnit[] Units, SignInPolicy? Policy = null, Employer[]? LegalEntities = null) : IdentifiedBy<RootOrganisationId>
{
    public RootOrganisationId Organisation => Id;
    public OrganisationUnit Root => Units[0];

    /// <summary>The sign-ins that this organisation accepts. An organisation that never set a policy accepts every one.</summary>
    [JsonIgnore] public SignInPolicy SignIn => Policy ?? SignInPolicy.NotChosen;

    /// <summary>The employers in the order that they were added. A new organisation has none, because its root may only administer.</summary>
    [JsonIgnore] public Employer[] Employers => LegalEntities ?? [];

    public static OrganisationChart Create(OrganisationProvisioned e) =>
        new(e.Organisation, e.Name, [new(e.RootUnit, null, e.Name)]);

    public OrganisationChart Apply(UnitAdded e) =>
        this with { Units = [.. Units, new(e.Unit, e.Parent, e.Name)] };

    public OrganisationChart Apply(SignInPolicyChanged e) =>
        this with { Policy = new(e.Providers, e.MaxAgeMinutes) };

    public OrganisationChart Apply(EmployerAdded e) =>
        this with { LegalEntities = [.. Employers, new(e.Employer, e.Name)] };

    public Employer? FindEmployer(EmployerId id) => Array.Find(Employers, employer => employer.Id == id);

    public OrganisationUnit? Find(OrganisationUnitId id) => Array.Find(Units, unit => unit.Id == id);

    public bool Contains(OrganisationUnitId id) => Find(id) is not null;

    /// <summary>The units from the given unit up to the root, starting with the unit itself.</summary>
    public IEnumerable<OrganisationUnit> PathToRoot(OrganisationUnitId id)
    {
        for (var unit = Find(id); unit is not null; unit = unit.Parent is { } parent ? Find(parent) : null)
            yield return unit;
    }

    /// <summary>The unit and every unit beneath it.</summary>
    public IEnumerable<OrganisationUnit> Subtree(OrganisationUnitId id) =>
        Units.Where(unit => PathToRoot(unit.Id).Any(step => step.Id == id));

    public int Depth(OrganisationUnitId id) => PathToRoot(id).Count() - 1;

    /// <summary>The units in tree order, each after its parent.</summary>
    public IEnumerable<OrganisationUnit> InTreeOrder()
    {
        IEnumerable<OrganisationUnit> Visit(OrganisationUnit unit) =>
            [unit, .. Units.Where(child => child.Parent == unit.Id).OrderBy(child => child.Name).SelectMany(Visit)];
        return Visit(Root);
    }

    /// <summary>Decides whether a unit can join the chart. The caller has already checked the actor's access.</summary>
    public UnitAdded DecideAddUnit(OrganisationUnitId unit, OrganisationUnitId parent, string name, DateTimeOffset now)
    {
        name = DisplayName.Validate(name, "A unit name");
        if (!Contains(parent))
            throw new InvalidCommandException("The parent unit isn't in this organisation.");
        if (Contains(unit))
            throw new InvalidCommandException("The unit already exists.");
        if (Units.Any(existing => existing.Parent == parent && string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidCommandException("The parent unit already has a unit with that name.");
        return new UnitAdded(unit, parent, name, now);
    }

    /// <summary>Decides whether an employer can join the organisation. The caller has already checked the actor's access.</summary>
    public EmployerAdded DecideAddEmployer(EmployerId employer, string name, DateTimeOffset now)
    {
        name = DisplayName.Validate(name, "An employer's name");
        if (FindEmployer(employer) is not null)
            throw new InvalidCommandException("The employer already exists.");
        if (Employers.Any(existing => string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidCommandException("The organisation already has an employer with that name.");
        return new EmployerAdded(employer, name, now);
    }

    /// <summary>
    /// Decides a new sign-in policy. The caller has already checked the actor's access. The actor's own session must
    /// meet the new policy, so that an administrator can't lock themselves out.
    /// </summary>
    public static SignInPolicyChanged DecideSignInPolicy(SignInPolicy policy, IReadOnlyCollection<SessionAuthentication> session, DateTimeOffset now)
    {
        if (policy.Check(session, now) is not null)
            throw new InvalidCommandException("Your own sign-in doesn't meet this policy. Sign in with an accepted provider first, then set it.");
        return new SignInPolicyChanged(policy.Providers, policy.MaxAgeMinutes, now);
    }
}
