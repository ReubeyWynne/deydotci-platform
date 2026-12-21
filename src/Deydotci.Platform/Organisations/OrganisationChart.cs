using JasperFx.Events.Aggregation;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Organisations;

public record OrganisationUnit(OrganisationUnitId Id, OrganisationUnitId? Parent, string Name);

/// <summary>
/// The operational units of one root organisation. Marten builds it from the organisation's stream.
/// Each unit has one parent. Legal ownership, positions and effective-dated restructures come later.
/// </summary>
public record OrganisationChart(RootOrganisationId Id, string Name, OrganisationUnit[] Units) : IdentifiedBy<RootOrganisationId>
{
    public RootOrganisationId Organisation => Id;
    public OrganisationUnit Root => Units[0];

    public static OrganisationChart Create(OrganisationProvisioned e) =>
        new(e.Organisation, e.Name, [new(e.RootUnit, null, e.Name)]);

    public OrganisationChart Apply(UnitAdded e) =>
        this with { Units = [.. Units, new(e.Unit, e.Parent, e.Name)] };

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
        name = name.Trim();
        if (name.Length is 0 or > 80)
            throw new InvalidCommandException("A unit name must have 1 to 80 characters.");
        if (!Contains(parent))
            throw new InvalidCommandException("The parent unit isn't in this organisation.");
        if (Contains(unit))
            throw new InvalidCommandException("The unit already exists.");
        if (Units.Any(existing => existing.Parent == parent && string.Equals(existing.Name, name, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidCommandException("The parent unit already has a unit with that name.");
        return new UnitAdded(unit, parent, name, now);
    }
}
