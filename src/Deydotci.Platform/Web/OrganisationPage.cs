using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Hyper;
using static Hyper.Widgets;

namespace Deydotci.Platform.Web;

public sealed record OrganisationPage(OrganisationOverview View, DateTimeOffset Now) : Page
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
        Workforce(),
    ]);

    private Widget Members() => Shell.Section("Members and grants", [
        View.Members.Length == 0 ? Text("No other members within your scope.").Class("muted") : null,
        .. View.Members.Select(member => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 6, children: [
            Text(member.DisplayName).Class("member-name"),
            .. member.Grants.Length == 0
                ? [Text("No grants").Class("muted")]
                : member.Grants.Select(g => GrantRow(g.Grant, g.Revocable ? member : null)),
        ]).Class("member")),
        Forms.Form($"{Base}/members", [
            Forms.Field("member", "Display name", "name"),
            Forms.Submit("Add member"),
        ], "Add a member"),
        View.Members.Length == 0 ? null : Forms.Form($"{Base}/grants", [
            Forms.Choice("grant", "Member", "member", [.. View.Members.Select(m => new ChoiceOption(m.Membership.ToString(), m.DisplayName))]),
            Forms.Choice("grant", "Role", "role", [.. RoleCatalogue.All.Select(r => new ChoiceOption(r.Id.Value, r.Name))]),
            Forms.Choice("grant", "Unit", "unit", UnitOptions(View.DelegableUnits)),
            Forms.Choice("grant", "Scope", "scope", [new("subtree", "This unit and the units beneath it"), new("only", "This unit only")]),
            Forms.Field("grant", "Start date (UTC, optional)", "from", required: false, type: InputType.Date),
            Forms.Field("grant", "End date (UTC, optional)", "until", required: false, type: InputType.Date),
            Text(OwnEnd() is { } end
                ? $"Access ends at the start of the end date. Leave it empty to end with your own access, on {end:d MMMM yyyy HH:mm} UTC."
                : "Access ends at the start of the end date. Leave it empty for access with no planned end.").Class("muted"),
            Forms.Hidden("grant", "grant", GrantId.New().ToString()),
            Forms.Submit("Grant access"),
        ], "Grant access"),
    ], "You see the members and grants within your own scope. Grants add up: a member sees a unit when any active grant covers it.");

    /// <summary>When the actor's own delegation ends, or nothing when it has no planned end.</summary>
    private DateTimeOffset? OwnEnd() =>
        View.Actor.Grants.Where(g => g.IsActive(Now) && g.Allows(PermissionKey.AccessDelegate))
            .Select(g => Delegation.CoverUntil(View.Actor, Chart, PermissionKey.AccessDelegate, g.Scope, Now).Until)
            .OrderByDescending(end => end ?? DateTimeOffset.MaxValue).FirstOrDefault();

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
