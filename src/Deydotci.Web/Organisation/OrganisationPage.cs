using System.Globalization;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Organisation;

[Route("GET /orgs/{Org}")]
public sealed partial record ShowOrganisation(string Org)
{
    public static async Task<IResult> Handle(ShowOrganisation route, IPlatformApi api, CancellationToken cancellation) =>
        new OrganisationPage(await api.GetOrganisation(route.Org, cancellation));
}

[Route("POST /orgs/{Org}/units")]
public sealed partial record CreateUnit(string Org)
{
    public static async Task<IResult> Handle(CreateUnit route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var name = form.Text("name");
        await api.AddUnit(route.Org, new() { Parent = form.Text("parent"), Name = name }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowOrganisation(route.Org).Url);
        var view = await api.GetOrganisation(route.Org, cancellation);
        var page = new OrganisationPage(view);
        return Patch.Combine([
            Patch.Widgets(page.ChartSection(), page.KpiStrip(), page.AddUnitForm()),
            Shell.CloseOverlay(OrganisationPage.AddUnitDrawer),
            Shell.ToastPatch($"Added unit {name}."),
        ]);
    }
}

[Route("POST /orgs/{Org}/employers")]
public sealed partial record CreateEmployer(string Org)
{
    public static async Task<IResult> Handle(CreateEmployer route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        var name = form.Text("name");
        await api.AddEmployer(route.Org, new() { Name = name }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowOrganisation(route.Org).Url);
        var view = await api.GetOrganisation(route.Org, cancellation);
        var page = new OrganisationPage(view);
        return Patch.Combine([
            Patch.Widgets(page.EmployersSection(), page.KpiStrip(), page.AddEmployerForm()),
            Shell.CloseOverlay(OrganisationPage.AddEmployerDrawer),
            Shell.ToastPatch($"Added employer {name}."),
        ]);
    }
}

[Route("POST /orgs/{Org}/sign-in-policy")]
public sealed partial record ChangeSignInPolicy(string Org)
{
    public static async Task<IResult> Handle(ChangeSignInPolicy route, FormInput form, HttpContext http, IPlatformApi api, CancellationToken cancellation)
    {
        await api.SetSignInPolicy(route.Org, new()
        {
            Providers = form.Text("providers").Split(',', StringSplitOptions.RemoveEmptyEntries), MaxAgeMinutes = form.Number("max-age"),
        }, cancellation);
        if (!http.IsDatastar()) return Results.Redirect(new ShowOrganisation(route.Org).Url);
        var view = await api.GetOrganisation(route.Org, cancellation);
        var page = new OrganisationPage(view);
        return Patch.Combine([
            Patch.Widgets(page.PolicySection(), page.PolicyForm()),
            Shell.CloseOverlay(OrganisationPage.PolicyDrawer),
            Shell.ToastPatch("Saved sign-in policy."),
        ]);
    }
}

/// <summary>The organisation's chart, employers, access summary, and sign-in policy as clean read surfaces with contextual drawers.</summary>
public sealed record OrganisationPage(OrganisationView View) : Page
{
    public const string AddUnitDrawer = "add-unit-drawer";
    public const string AddEmployerDrawer = "add-employer-drawer";
    public const string PolicyDrawer = "edit-policy-drawer";

    public override string Title => $"{View.Context.Name} · deydotci";

    protected override Widget Scaffold() => Shell.Organisation(
        View.Context,
        Area.Overview,
        [
            KpiStrip(),
            Row(children: [
                Expanded(ChartSection()),
                Expanded(Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 32, children: [
                    EmployersSection(),
                    Shell.Section("Your access", View.YourGrants.Count == 0
                        ? [Text("No grants", TextStyle.Muted)]
                        : [.. View.YourGrants.Select(grant => Shell.Grant(grant))]),
                    View.SignInPolicy is null ? null : PolicySection(),
                ])),
            ]).Class("dc-split"),
        ],
        heading: View.Context.Name,
        subtitle: "Organisation chart, legal employers, your access, and sign-in policy.",
        overlays: [
            View.ManageableUnits.Count == 0 ? null : Shell.Drawer(AddUnitDrawer, "Add a unit", AddUnitForm(),
                "Units define how access and workforce records are scoped."),
            !View.CanAddEmployers ? null : Shell.Drawer(AddEmployerDrawer, "Add an employer", AddEmployerForm(),
                "Legal entities that employ people across one or more units."),
            View.SignInPolicy is null ? null : Shell.Drawer(PolicyDrawer, "Sign-in policy", PolicyForm(),
                "Every member's session must meet this policy. Your own sign-in must meet it before you can save it."),
        ]);

    internal Widget KpiStrip() => Row(children: [
        Shell.Kpi(View.Units.Count.ToString(CultureInfo.InvariantCulture), View.Units.Count == 1 ? "Unit" : "Units"),
        Shell.Kpi(View.Employers.Count.ToString(CultureInfo.InvariantCulture), View.Employers.Count == 1 ? "Employer" : "Employers"),
        Shell.Kpi(View.YourGrants.Count(g => g.Status == GrantStatus.Active).ToString(CultureInfo.InvariantCulture), "Your active grants"),
    ], key: "org-kpis").Class("dc-kpis");

    internal Widget ChartSection() => Shell.Section("Organisation chart", [
        View.Units.Count == 0
            ? Text("No units yet.", TextStyle.Muted)
            : Container(child: Tree("org-tree", BuildTree(View.Units), "Organisation chart")).Class("dc-tree-wrap"),
    ], actions: View.ManageableUnits.Count == 0 ? null : [
        Button("Add unit", variant: ButtonVariant.Outline, command: Command.ShowModal(AddUnitDrawer)),
    ], key: "org-chart");

    internal Widget AddUnitForm() => Container(key: "add-unit-form", child:
        Forms.Post(new CreateUnit(View.Context.Id), "Add a unit", [
            Forms.Units("unit", "Parent unit", "parent", View.ManageableUnits),
            Forms.Input("unit", "Unit name", "name"),
            Forms.Submit("Add unit"),
        ], formKey: AddUnitDrawer));

    internal Widget EmployersSection() => Shell.Section("Employers", [
        View.Employers.Count == 0
            ? Text("No employers yet", TextStyle.Muted)
            : Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                .. View.Employers.Select(employer => Row(crossAxisAlignment: CrossAxisAlignment.Center, children: [
                    Text(employer.Name).Class("employer"),
                ]).Class("dc-ledger-row")),
            ]).Class("dc-ledger"),
    ], "The legal entities that employ people. One employer can staff several units.",
    actions: !View.CanAddEmployers ? null : [
        Button("Add employer", variant: ButtonVariant.Outline, command: Command.ShowModal(AddEmployerDrawer)),
    ], key: "org-employers");

    internal Widget AddEmployerForm() => Container(key: "add-employer-form", child:
        Forms.Post(new CreateEmployer(View.Context.Id), "Add an employer", [
            Forms.Input("employer", "Employer name", "name", View.Employers.Count == 0 ? View.Context.Name : null),
            Forms.Submit("Add employer"),
        ], formKey: AddEmployerDrawer));

    private static readonly (string Value, string Label)[] Ages =
        [("", "Any age"), ("60", "1 hour"), ("480", "8 hours"), ("1440", "24 hours")];

    internal Widget PolicySection()
    {
        var policy = View.SignInPolicy!;
        var accepted = policy.Providers.Count == 0
            ? "Any trusted provider"
            : string.Join(" or ", policy.Providers.Select(key => policy.Available.FirstOrDefault(p => p.Key == key)?.Name ?? key));
        var maxAge = policy.MaxAgeMinutes is { } minutes
            ? Ages.FirstOrDefault(a => a.Value == minutes.ToString(CultureInfo.InvariantCulture)).Label ?? $"{minutes} minutes"
            : "Any age";

        return Shell.Section("Sign-in policy", [
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                    Expanded(Text("Accepted sign-ins", TextStyle.Muted)),
                    Text(accepted),
                ]).Class("dc-ledger-row"),
                Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                    Expanded(Text("Maximum age", TextStyle.Muted)),
                    Text(maxAge),
                ]).Class("dc-ledger-row"),
            ]).Class("dc-ledger"),
        ], "Every member's session must meet this policy.",
        actions: [Button("Edit policy", variant: ButtonVariant.Outline, command: Command.ShowModal(PolicyDrawer))],
        key: "org-policy");
    }

    /// <summary>The current choice comes first in each list, because a browser selects the first option.</summary>
    internal Widget PolicyForm()
    {
        var policy = View.SignInPolicy!;
        var provider = string.Join(",", policy.Providers);
        var age = policy.MaxAgeMinutes?.ToString(CultureInfo.InvariantCulture) ?? "";
        IEnumerable<(string Value, string Label)> providers =
            [("", "Any provider that the platform trusts"), .. policy.Available.Select(p => (p.Key, "Only " + p.Name))];
        if (policy.Providers.Count > 1)
            providers = providers.Append((provider, string.Join(" or ", policy.Providers.Select(key => policy.Available.FirstOrDefault(p => p.Key == key)?.Name ?? key))));
        IEnumerable<(string Value, string Label)> ages = Ages.Any(a => a.Value == age) ? Ages : Ages.Append((age, $"{age} minutes"));
        ChoiceOption[] CurrentFirst(IEnumerable<(string Value, string Label)> options, string current) =>
            [.. options.OrderByDescending(o => o.Value == current).Select(o => new ChoiceOption(o.Value, o.Label))];

        return Container(key: "edit-policy-form", child:
            Forms.Post(new ChangeSignInPolicy(View.Context.Id), "Set the sign-in policy", [
                Forms.Choice("policy", "Accepted sign-ins", "providers", CurrentFirst(providers, provider), required: false),
                Forms.Choice("policy", "Maximum age of a sign-in", "max-age", CurrentFirst(ages, age), required: false),
                Forms.Submit("Save policy"),
            ], formKey: PolicyDrawer));
    }

    private static IReadOnlyList<TreeNode> BuildTree(IReadOnlyList<UnitView> units)
    {
        var path = new Stack<UnitView>();
        var rootUnits = new List<UnitView>();
        var childUnits = units.ToDictionary(u => u.Id, _ => new List<UnitView>(), StringComparer.Ordinal);
        foreach (var unit in units)
        {
            while (path.Count > 0 && path.Peek().Depth >= unit.Depth) path.Pop();
            if (path.Count == 0) rootUnits.Add(unit);
            else childUnits[path.Peek().Id].Add(unit);
            path.Push(unit);
        }
        TreeNode Convert(UnitView unit) => new("u-" + unit.Id, unit.Name)
        {
            Children = [.. childUnits[unit.Id].Select(Convert)],
            Expanded = true,
        };
        return [.. rootUnits.Select(Convert)];
    }
}
