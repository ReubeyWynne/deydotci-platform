using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Organisation;

/// <summary>The employers of an organisation. The button opens the drawer of <see cref="AddEmployerForm"/>.</summary>
internal sealed partial record EmployerList(IReadOnlyList<EmployerView> Employers, bool CanAdd) : Component
{
    public override Key? Key => "org-employers";

    protected override Widget Build() => Shell.Section("Employers", [
        Employers.Count == 0 ? Text("No employers yet", TextStyle.Muted) : Rows(),
    ], "The legal entities that employ people. One employer can staff several units.", actions: [
        CanAdd ? Button("Add employer", variant: ButtonVariant.Outline, command: Command.ShowModal(AddEmployerForm.Drawer)) : null,
    ]);

    private Widget Rows() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        .. Employers.Select(employer => Shell.LedgerRow(Text(employer.Name).Class("employer"))),
    ]);
}

/// <summary>Adds an employer. <paramref name="SuggestedName"/> fills in the name of the first one.</summary>
internal sealed partial record AddEmployerForm(ShowOrganisation Address, string? SuggestedName) : Component
{
    /// <summary>The drawer around the form.</summary>
    public const string Drawer = "add-employer-drawer";

    public override Key? Key => "add-employer-form";

    protected override Widget Build() => Container(child: Forms.Post(new CreateEmployer(Address.Org), "Add an employer", [
        Forms.Input("employer", "Employer name", "name", SuggestedName),
        Forms.Submit("Add employer"),
    ], formKey: Drawer));
}
