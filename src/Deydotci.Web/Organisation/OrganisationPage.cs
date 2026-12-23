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
    public static async Task<IResult> Handle(CreateUnit route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.AddUnit(route.Org, new() { Parent = form.Text("parent"), Name = form.Text("name") }, cancellation);
        return Results.Redirect(new ShowOrganisation(route.Org).Url);
    }
}

[Route("POST /orgs/{Org}/employers")]
public sealed partial record CreateEmployer(string Org)
{
    public static async Task<IResult> Handle(CreateEmployer route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.AddEmployer(route.Org, new() { Name = form.Text("name") }, cancellation);
        return Results.Redirect(new ShowOrganisation(route.Org).Url);
    }
}

[Route("POST /orgs/{Org}/sign-in-policy")]
public sealed partial record ChangeSignInPolicy(string Org)
{
    public static async Task<IResult> Handle(ChangeSignInPolicy route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.SetSignInPolicy(route.Org, new()
        {
            Providers = form.Text("providers").Split(',', StringSplitOptions.RemoveEmptyEntries), MaxAgeMinutes = form.Number("max-age"),
        }, cancellation);
        return Results.Redirect(new ShowOrganisation(route.Org).Url);
    }
}

/// <summary>The organisation's chart, the member's own access, and the settings that the member can change.</summary>
public sealed record OrganisationPage(OrganisationView View) : Page
{
    public override string Title => $"{View.Context.Name} · deydotci";

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Overview, [
        Shell.Section("Your access", View.YourGrants.Count == 0
            ? [Text("No grants", TextStyle.Muted)]
            : [.. View.YourGrants.Select(grant => Shell.Grant(grant))]),
        Shell.Section("Organisation chart", [
            Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 4, children: [
                .. View.Units.Select(unit => Padding(EdgeInsets.Only(left: Math.Min(unit.Depth, 6) * 20), Text(unit.Name).Class("unit"))),
            ]),
            View.ManageableUnits.Count == 0 ? null : Forms.InDialog("Add a unit", new CreateUnit(View.Context.Id), "add-unit", [
                Forms.Units("unit", "Parent unit", "parent", View.ManageableUnits),
                Forms.Input("unit", "Unit name", "name"),
                Forms.Submit("Add unit"),
            ]),
        ]),
        Shell.Section("Employers", [
            View.Employers.Count == 0 ? Text("No employers yet", TextStyle.Muted)
                : Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 4, children: [.. View.Employers.Select(employer => Text(employer.Name).Class("employer"))]),
            !View.CanAddEmployers ? null : Forms.InDialog("Add an employer", new CreateEmployer(View.Context.Id), "add-employer", [
                Forms.Input("employer", "Employer name", "name", View.Employers.Count == 0 ? View.Context.Name : null),
                Forms.Submit("Add employer"),
            ]),
        ], "The legal entities that employ people. One employer can staff several units."),
        View.SignInPolicy is null ? null : SignInPolicy(View.SignInPolicy),
    ], heading: View.Context.Name);

    private static readonly (string Value, string Label)[] Ages =
        [("", "Any age"), ("60", "1 hour"), ("480", "8 hours"), ("1440", "24 hours")];

    /// <summary>The current choice comes first in each list, because a browser selects the first option.</summary>
    private Widget SignInPolicy(SignInPolicyView policy)
    {
        var provider = string.Join(",", policy.Providers);
        var age = policy.MaxAgeMinutes?.ToString(CultureInfo.InvariantCulture) ?? "";
        IEnumerable<(string Value, string Label)> providers =
            [("", "Any provider that the platform trusts"), .. policy.Available.Select(p => (p.Key, "Only " + p.Name))];
        if (policy.Providers.Count > 1)
            providers = providers.Append((provider, string.Join(" or ", policy.Providers.Select(key => policy.Available.FirstOrDefault(p => p.Key == key)?.Name ?? key))));
        IEnumerable<(string Value, string Label)> ages = Ages.Any(a => a.Value == age) ? Ages : Ages.Append((age, $"{age} minutes"));
        ChoiceOption[] CurrentFirst(IEnumerable<(string Value, string Label)> options, string current) =>
            [.. options.OrderByDescending(o => o.Value == current).Select(o => new ChoiceOption(o.Value, o.Label))];
        return Shell.Section("Sign-in policy", [
            Row(children: [Setting("Accepted sign-ins", providers, provider), Setting("Maximum age of a sign-in", ages, age)]).Class("settings"),
            Forms.InDialog("Set the sign-in policy", new ChangeSignInPolicy(View.Context.Id), "set-policy", [
                Forms.Choice("policy", "Accepted sign-ins", "providers", CurrentFirst(providers, provider), required: false),
                Forms.Choice("policy", "Maximum age of a sign-in", "max-age", CurrentFirst(ages, age), required: false),
                Text("Your own sign-in must meet the policy before you can save it.", TextStyle.Muted),
                Forms.Submit("Save policy"),
            ]),
        ], "Every member's session must meet this policy.");
    }

    private static Widget Setting(string label, IEnumerable<(string Value, string Label)> options, string current) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 2, children: [
            Text(label, TextStyle.Muted), Text(options.FirstOrDefault(o => o.Value == current).Label ?? current),
        ]);
}
