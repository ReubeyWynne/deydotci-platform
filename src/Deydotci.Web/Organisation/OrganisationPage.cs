using System.Globalization;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Organisation;

/// <summary>
/// The overview of an organisation: its chart, its employers, the viewer's access and the sign-in policy. It decides which
/// parts each change patches. The parts only draw what they receive.
/// </summary>
public sealed record OrganisationPage(OrganisationView View) : Page, IOrganisationPage
{
    public override string Title => $"{View.Context.Name} · deydotci";
    public OrganisationContext Context => View.Context;
    public Area Area => Area.Overview;

    private ShowOrganisation Address => new(View.Context.Id);

    private bool CanAddUnits => View.ManageableUnits.Count > 0;

    protected override Widget Scaffold() => Shell.Content(
        [
            Totals(),
            Split(Breakpoint.Md, secondaryWidth: Length.Percent(40), spacing: 40,
                primary: Chart(),
                secondary: Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 32, children: [
                    Employers(),
                    new YourAccess(View.YourGrants),
                    View.SignInPolicy is { } policy ? new SignInPolicySection(policy) : null,
                ])),
        ],
        heading: View.Context.Name,
        subtitle: "Organisation chart, legal employers, your access, and sign-in policy.",
        overlays: [
            !CanAddUnits ? null : Shell.Drawer(AddUnitForm.Drawer, "Add a unit", UnitForm(),
                "Units define how access and workforce records are scoped."),
            !View.CanAddEmployers ? null : Shell.Drawer(AddEmployerForm.Drawer, "Add an employer", EmployerForm(),
                "Legal entities that employ people across one or more units."),
            View.SignInPolicy is not { } current ? null : Shell.Drawer(SignInPolicyForm.Drawer, "Sign-in policy", new SignInPolicyForm(Address, current),
                "Every member's session must meet this policy. Your own sign-in must meet it before you can save it."),
        ]);

    /// <summary>A unit was added. The next one can have it as its parent, so the form changes too.</summary>
    internal Patch UnitsChanged() => Patch.Widgets(Chart(), Totals(), UnitForm());

    /// <summary>An employer was added. The form suggests a name only for the first one, so it changes too.</summary>
    internal Patch EmployersChanged() => Patch.Widgets(Employers(), Totals(), EmployerForm());

    /// <summary>The sign-in policy was saved. The form starts from the new one.</summary>
    internal Patch PolicyChanged() => View.SignInPolicy is { } policy
        ? Patch.Widgets(new SignInPolicySection(policy), new SignInPolicyForm(Address, policy))
        : Patch.None;

    private OrganisationTotals Totals() => new(View.Units.Count, View.Employers.Count, View.YourGrants.Count(grant => grant.Status == GrantStatus.Active));

    private OrganisationChart Chart() => new(View.Units, CanAddUnits);

    private AddUnitForm UnitForm() => new(Address, View.ManageableUnits);

    private EmployerList Employers() => new(View.Employers, View.CanAddEmployers);

    private AddEmployerForm EmployerForm() => new(Address, SuggestedName: View.Employers.Count == 0 ? View.Context.Name : null);
}

internal sealed partial record OrganisationTotals(int Units, int Employers, int ActiveGrants) : Component
{
    public override Key? Key => "org-kpis";

    protected override Widget Build() => Shell.Kpis([
        Shell.Kpi(Units.ToString(CultureInfo.InvariantCulture), Units == 1 ? "Unit" : "Units"),
        Shell.Kpi(Employers.ToString(CultureInfo.InvariantCulture), Employers == 1 ? "Employer" : "Employers"),
        Shell.Kpi(ActiveGrants.ToString(CultureInfo.InvariantCulture), "Your active grants"),
    ]);
}

/// <summary>The grants of the viewer. Only the members page changes them.</summary>
internal sealed partial record YourAccess(IReadOnlyList<GrantView> Grants) : Component
{
    protected override Widget Build() => Shell.Section("Your access", [
        Grants.Count == 0 ? Text("No grants", TextStyle.Muted) : null,
        .. Grants.Select(grant => Shell.Grant(grant)),
    ]);
}
