using System.Globalization;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Workforce;

/// <summary>Who revealed confidential details, or tried to, within the viewer's audit scope. It never shows a value.</summary>
public sealed record DisclosureAuditPage(DisclosuresView View) : Page, IOrganisationPage
{
    public override string Title => "Disclosure audit · deydotci";
    public OrganisationContext Context => View.Context;
    public Area Area => Area.Audit;

    protected override Widget Scaffold() => Shell.Content(
        [
            View.Rows.Count == 0
                ? Text("There are no attempts that you can see.", TextStyle.Muted)
                : Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 12, children: [
                    Shell.FilterBar("audit-list", "Filter audit by member, worker, detail, or outcome…", "audit-count", $"{View.Rows.Count} shown"),
                    Container(key: "audit-list", child: DataList(View.Rows, [
                        new("Time (UTC)", row => Mono(row.At.UtcDateTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture))),
                        new("Member", row => Text(row.Member)),
                        new("Worker", row => Text(row.Worker)),
                        new("Detail", row => Text(Labels.Of(row.Kind))),
                        new("Purpose", row => Text(Labels.Of(row.Purpose))),
                        new("Outcome", row => StatusDot(row.Result == DisclosureResult.Disclosed ? Status.Success : Status.Warning, Labels.Of(row.Result))),
                    ])),
                ]),
            Shell.Pages(View.Paging, page => new ListDisclosures(View.Context.Id, page)),
        ],
        heading: "Disclosure audit",
        subtitle: "Attempts to reveal a confidential detail that you can see, newest first. The audit names the kind of detail and never its value.");
}
