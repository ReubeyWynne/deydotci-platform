using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Hyper;
using static Hyper.Widgets;

namespace Deydotci.Platform.Web;

public sealed record OrganisationPage(OrganisationOverview View, DateTimeOffset Now, IdentityProviders Providers, bool DevelopmentSignIn) : Page
{
    public override string Title => $"{View.Chart.Name} · deydotci";

    private OrganisationChart Chart => View.Chart;
    private string Base => $"/orgs/{Chart.Organisation.ToTenantId()}";

    protected override Widget Scaffold() => Shell.Frame(View.Actor.DisplayName, [
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 4, children: [
            Text("ROOT ORGANISATION").Class("eyebrow"),
            Text(Chart.Name).Class("page-title"),
        ]),
        Shell.Section("Your access", [.. GrantRows(View.Actor)]),
        Shell.Section("Organisation chart", [
            .. Chart.InTreeOrder().Select(unit =>
                Text(unit.Name).Class("unit depth-" + Math.Min(Chart.Depth(unit.Id), 6))),
            View.ManageableUnits.Length == 0 ? null : Forms.Form($"{Base}/units", [
                Forms.Choice("unit", "Parent unit", "parent", UnitOptions(View.ManageableUnits)),
                Forms.Field("unit", "Unit name", "name"),
                Forms.Submit("Add unit"),
            ], "Add a unit"),
        ]),
        View.CanDelegate ? Members() : null,
        View.CanSetSignInPolicy && Providers.All.Count > 0 ? SignInPolicySection() : null,
        Workforce(),
    ]);

    private Widget Members() => Shell.Section("Members and grants", [
        View.Members.Length == 0 ? Text("No other members within your scope.").Class("muted") : null,
        .. View.Members.Select(member => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 6, children: [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
                Expanded(Text(member.DisplayName).Class("member-name")),
                !View.CanEndMemberships ? null : Forms.InlineForm($"{Base}/members/revoke", [
                    Forms.Hidden("end" + member.Membership, "member", member.Membership.ToString()),
                    RawButton(Text("End membership"), submit: true).Class("button quiet"),
                ], $"End the membership of {member.DisplayName}"),
            ]),
            .. member.Grants.Length == 0
                ? [Text("No grants").Class("muted")]
                : member.Grants.Select(g => GrantRow(g.Grant, g.Revocable ? member : null)),
        ]).Class("member")),
        Providers.All.Count == 0 ? null : Forms.Form($"{Base}/invitations", [
            Forms.Field("invite", "Name of the person to invite", "name"),
            Forms.Submit("Create invitation"),
        ], "Invite a member"),
        !DevelopmentSignIn ? null : Forms.Form($"{Base}/members", [
            Forms.Field("member", "Display name", "name"),
            Forms.Hidden("member", "membership", MembershipId.New().ToString()),
            Forms.Hidden("member", "identity", IdentityId.New().ToString()),
            Forms.Submit("Add member"),
        ], "Add a member"),
        View.Members.Length == 0 ? null : Forms.Form($"{Base}/grants", [
            Forms.Choice("grant", "Member", "member", [.. View.Members.Select(m => new ChoiceOption(m.Membership.ToString(), m.DisplayName))]),
            Forms.Choice("grant", "Role", "role", [.. RoleCatalogue.All.Select(r => new ChoiceOption(r.Id.Value, r.Name))]),
            Forms.Choice("grant", "Unit", "unit", UnitOptions(View.DelegableUnits)),
            Forms.Choice("grant", "Scope", "scope", [new("subtree", "This unit and the units beneath it"), new("only", "This unit only")]),
            Forms.Field("grant", "Start date (UTC, optional)", "from", required: false, type: InputType.Date),
            Forms.Field("grant", "End date (UTC, optional)", "until", required: false, type: InputType.Date),
            Text("Access ends at the start of the end date. Leave the end blank to inherit the limit of your own authority for the selected scope and period.").Class("muted"),
            Forms.Hidden("grant", "grant", GrantId.New().ToString()),
            Forms.Submit("Grant access"),
        ], "Grant access"),
    ], "You see the members and grants within your own scope. Grants add up: a member sees a unit when any active grant covers it.");

    private static readonly (string Value, string Label)[] Ages =
        [("", "Any age"), ("60", "1 hour"), ("480", "8 hours"), ("1440", "24 hours")];

    /// <summary>The current choice comes first in each list, because a browser selects the first option.</summary>
    private Widget SignInPolicySection()
    {
        var policy = Chart.SignIn;
        var provider = string.Join(",", policy.Providers);
        var age = policy.MaxAgeMinutes?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        IEnumerable<(string Value, string Label)> providers =
            [("", "Any provider that the platform trusts"), .. Providers.All.Select(p => (p.Key, "Only " + p.Name))];
        if (policy.Providers.Length > 1) providers = providers.Append((provider, string.Join(" or ", policy.Providers.Select(Providers.NameOf))));
        IEnumerable<(string Value, string Label)> ages = Ages.Any(a => a.Value == age) ? Ages : Ages.Append((age, $"{age} minutes"));
        ChoiceOption[] CurrentFirst(IEnumerable<(string Value, string Label)> options, string current) =>
            [.. options.OrderByDescending(o => o.Value == current).Select(o => new ChoiceOption(o.Value, o.Label))];
        return Shell.Section("Sign-in policy", [
            Forms.Form($"{Base}/sign-in-policy", [
                Forms.Choice("policy", "Accepted sign-ins", "providers", CurrentFirst(providers, provider), required: false),
                Forms.Choice("policy", "Maximum age of a sign-in", "max-age", CurrentFirst(ages, age), required: false),
                Forms.Submit("Save policy"),
            ], "Set the sign-in policy"),
        ], "Every member's session must meet this policy. Your own sign-in must meet it before you can save it.");
    }

    private IEnumerable<Widget> GrantRows(MemberAccess member)
    {
        if (member.Grants.Length == 0)
            yield return Text("No grants").Class("muted");
        foreach (var grant in member.Grants) yield return GrantRow(grant, null);
    }

    /// <summary>One grant, with a revoke button when <paramref name="revocableFrom"/> names the member who holds it.</summary>
    private Widget GrantRow(Grant grant, MemberEntry? revocableFrom)
    {
        var role = RoleCatalogue.Find(grant.Role)?.Name ?? grant.Role.Value;
        var status = grant.Revoked ? "revoked" : grant.IsActive(Now) ? "active" : grant.Period.From > Now ? "scheduled" : "expired";
        var period = grant.Period.Until is { } until ? $", until {until:d MMM yyyy}" : "";
        return Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
            Expanded(Text($"{role} on {grant.Scope.Describe(Chart)}{period}")),
            Text(status).Class("status " + status),
            revocableFrom is null ? null : Forms.InlineForm($"{Base}/grants/revoke", [
                Forms.Hidden("revoke" + grant.Id, "member", revocableFrom.Membership.ToString()),
                Forms.Hidden("revoke" + grant.Id, "grant", grant.Id.ToString()),
                RawButton(Text("Revoke"), submit: true).Class("button quiet"),
            ], $"Revoke {role} from {revocableFrom.DisplayName}"),
        ]).Class("grant");
    }

    private Widget Workforce()
    {
        var page = View.Workers;
        return Shell.Section("Workforce records", [
            Text($"Records you can read: {page.Total}").Class("total"),
            page.Rows.Length == 0 ? null : RawTable(
                [Text("Name"), Text("Unit")],
                [.. page.Rows.Select(row => (IReadOnlyList<Widget?>)[
                    Link($"{Base}/workers/{row.Worker}", Text(row.Name), navigation: LinkNavigation.Document),
                    Text(row.UnitName),
                ])],
                caption: "Workforce records").Class("table"),
            Row(spacing: 12, crossAxisAlignment: CrossAxisAlignment.Center, children: [
                page.Page > 1 ? Link($"{Base}?page={page.Page - 1}", Text("Previous"), navigation: LinkNavigation.Document) : null,
                Text($"Page {page.Page} of {page.PageCount}").Class("muted"),
                page.Page < page.PageCount ? Link($"{Base}?page={page.Page + 1}", Text("Next"), navigation: LinkNavigation.Document) : null,
                Expanded(SizedBox()),
                !View.CanAudit ? null : Link($"{Base}/disclosures", Text("Disclosure audit"), navigation: LinkNavigation.Document),
                Link($"{Base}/workers.csv", Text("Export CSV"), navigation: LinkNavigation.Document),
            ]),
            View.WritableUnits.Length == 0 ? null : Forms.Form($"{Base}/workers", [
                Forms.Choice("worker", "Unit", "unit", UnitOptions(View.WritableUnits)),
                Forms.Field("worker", "Name", "name"),
                Forms.Hidden("worker", "worker", WorkerId.New().ToString()),
                Forms.Submit("Register worker"),
            ], "Register a worker"),
        ], "Placeholder records. They prove that lists, totals and exports apply your scope.");
    }

    private IReadOnlyList<ChoiceOption> UnitOptions(IReadOnlyCollection<OrganisationUnitId> units) =>
        [.. Chart.InTreeOrder().Where(u => units.Contains(u.Id))
            .Select(u => new ChoiceOption(u.Id.ToString(), new string('·', Chart.Depth(u.Id) * 2) + (Chart.Depth(u.Id) > 0 ? " " : "") + u.Name))];
}
