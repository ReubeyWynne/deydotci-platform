using System;
using System.Linq;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Organisations;

/// <summary>A small chart for checks: Acme at the root, North with North East beneath it, and South. Two employers staff it.</summary>
public sealed class SampleChart
{
    public static readonly DateTimeOffset Start = new(2026, 1, 5, 9, 0, 0, TimeSpan.Zero);

    public RootOrganisationId Organisation { get; } = RootOrganisationId.New();
    public OrganisationUnitId Root { get; } = OrganisationUnitId.New();
    public OrganisationUnitId North { get; } = OrganisationUnitId.New();
    public OrganisationUnitId NorthEast { get; } = OrganisationUnitId.New();
    public OrganisationUnitId South { get; } = OrganisationUnitId.New();
    public EmployerId Employer { get; } = EmployerId.New();
    public EmployerId OtherEmployer { get; } = EmployerId.New();
    public OrganisationChart Chart { get; }

    public SampleChart()
    {
        var chart = OrganisationChart.Create(new OrganisationProvisioned(Organisation, "Acme", Root, Start));
        chart = chart.Apply(chart.DecideAddUnit(North, Root, "North", Start));
        chart = chart.Apply(chart.DecideAddUnit(NorthEast, North, "North East", Start));
        chart = chart.Apply(chart.DecideAddUnit(South, Root, "South", Start));
        chart = chart.Apply(chart.DecideAddEmployer(Employer, "Acme Ltd", Start));
        Chart = chart.Apply(chart.DecideAddEmployer(OtherEmployer, "Acme Care Ltd", Start));
    }
}

public class OrganisationChartTests
{
    private readonly SampleChart sample = new();

    [Fact]
    public void PathToRootStartsAtTheUnit() =>
        Assert.Equal(["North East", "North", "Acme"], sample.Chart.PathToRoot(sample.NorthEast).Select(u => u.Name));

    [Fact]
    public void SubtreeIncludesDescendantsOnly() =>
        Assert.Equal(["North", "North East"], sample.Chart.Subtree(sample.North).Select(u => u.Name));

    [Fact]
    public void TreeOrderPutsEachUnitAfterItsParent() =>
        Assert.Equal(["Acme", "North", "North East", "South"], sample.Chart.InTreeOrder().Select(u => u.Name));

    [Fact]
    public void RejectsAMissingParentAndASiblingWithTheSameName()
    {
        Assert.Throws<InvalidCommandException>(() =>
            sample.Chart.DecideAddUnit(OrganisationUnitId.New(), OrganisationUnitId.New(), "West", SampleChart.Start));
        Assert.Throws<InvalidCommandException>(() =>
            sample.Chart.DecideAddUnit(OrganisationUnitId.New(), sample.Root, " north ", SampleChart.Start));
        Assert.Throws<InvalidCommandException>(() =>
            sample.Chart.DecideAddUnit(OrganisationUnitId.New(), sample.Root, "", SampleChart.Start));
    }

    [Fact]
    [Verifies(typeof(OrganisationChart), nameof(OrganisationChart.DecideAddEmployer))]
    public void EmployersHaveDistinctNamesAndANewOrganisationHasNone()
    {
        Assert.Empty(OrganisationChart.Create(new OrganisationProvisioned(sample.Organisation, "Acme", sample.Root, SampleChart.Start)).Employers);
        Assert.Equal(["Acme Ltd", "Acme Care Ltd"], sample.Chart.Employers.Select(employer => employer.Name));
        foreach (var (id, name) in new[] { (EmployerId.New(), " acme ltd "), (EmployerId.New(), " "), (sample.Employer, "New Ltd") })
            Assert.Throws<InvalidCommandException>(() => sample.Chart.DecideAddEmployer(id, name, SampleChart.Start));
    }
}
