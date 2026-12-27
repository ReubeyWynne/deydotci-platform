using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Organisation;

/// <summary>The units of an organisation as a tree. The button opens the drawer of <see cref="AddUnitForm"/>.</summary>
internal sealed partial record OrganisationChart(IReadOnlyList<UnitView> Units, bool CanAdd) : Component
{
    public override Key? Key => "org-chart";

    protected override Widget Build() => Shell.Section("Organisation chart", [
        Units.Count == 0 ? Text("No units yet.", TextStyle.Muted) : Tree("org-tree", Nodes(Units), "Organisation chart"),
    ], actions: [
        CanAdd ? Button("Add unit", variant: ButtonVariant.Outline, command: Command.ShowModal(AddUnitForm.Drawer)) : null,
    ]);

    /// <summary>The API lists each unit before the units beneath it, and gives only the depth of each.</summary>
    private static IReadOnlyList<TreeNode> Nodes(IReadOnlyList<UnitView> units)
    {
        var path = new Stack<UnitView>();
        var roots = new List<UnitView>();
        var children = units.ToDictionary(unit => unit.Id, _ => new List<UnitView>(), StringComparer.Ordinal);
        foreach (var unit in units)
        {
            while (path.Count > 0 && path.Peek().Depth >= unit.Depth) path.Pop();
            (path.Count == 0 ? roots : children[path.Peek().Id]).Add(unit);
            path.Push(unit);
        }
        TreeNode Node(UnitView unit) => new("u-" + unit.Id, unit.Name) { Children = [.. children[unit.Id].Select(Node)], Expanded = true };
        return [.. roots.Select(Node)];
    }
}

/// <summary>Adds a unit beneath one of <paramref name="Parents"/>.</summary>
internal sealed partial record AddUnitForm(ShowOrganisation Address, IReadOnlyList<UnitView> Parents) : Component
{
    /// <summary>The drawer around the form.</summary>
    public const string Drawer = "add-unit-drawer";

    public override Key? Key => "add-unit-form";

    protected override Widget Build() => Container(child: Forms.Post(new CreateUnit(Address.Org), "Add a unit", [
        Forms.Units("unit", "Parent unit", "parent", Parents),
        Forms.Input("unit", "Unit name", "name"),
        Forms.Submit("Add unit"),
    ], formKey: Drawer));
}
