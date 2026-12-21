using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Access;

/// <summary>
/// The units that a grant applies to: one unit, or one unit and everything beneath it.
/// </summary>
public readonly record struct AccessScope(OrganisationUnitId Unit, bool IncludesDescendants)
{
    public static AccessScope Only(OrganisationUnitId unit) => new(unit, false);
    public static AccessScope Subtree(OrganisationUnitId unit) => new(unit, true);

    public bool Covers(OrganisationUnitId target, OrganisationChart chart)
    {
        var unit = Unit;
        return target == unit || IncludesDescendants && chart.PathToRoot(target).Any(step => step.Id == unit);
    }

    /// <summary>Whether this scope includes every unit that the other scope includes.</summary>
    public bool Covers(AccessScope other, OrganisationChart chart) =>
        other.IncludesDescendants
            ? IncludesDescendants && Covers(other.Unit, chart)
            : Covers(other.Unit, chart);

    public string Describe(OrganisationChart chart)
    {
        var name = chart.Find(Unit)?.Name ?? "an unknown unit";
        return IncludesDescendants ? $"{name} and the units beneath it" : $"{name} only";
    }
}
