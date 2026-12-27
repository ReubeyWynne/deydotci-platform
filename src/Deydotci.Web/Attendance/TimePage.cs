using System.Globalization;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Attendance;

/// <summary>
/// One week of time in the units where the viewer can read it. It decides what an approval patches. The parts below only
/// draw what they receive.
/// </summary>
public sealed record TimePage(TimeView View) : Page, IOrganisationPage
{
    public override string Title => $"Attendance of {View.Context.Name} · deydotci";
    public OrganisationContext Context => View.Context;
    public Area Area => Area.Attendance;

    private ListTime Week => new(View.Context.Id, View.Monday);

    protected override Widget Scaffold() => Shell.Content(
        [Totals(), Entries()],
        heading: TimeText.Week(View.Monday),
        subtitle: "Recorded and approved time for the units in your scope.",
        actions: [
            GoButton(Week with { Day = View.Monday.AddDays(-7) }, "Previous"),
            GoButton(Week with { Day = null }, "This week"),
            GoButton(Week with { Day = View.Monday.AddDays(7) }, "Next"),
        ]);

    /// <summary>An entry was approved, which changes its row and the totals of the week.</summary>
    internal Patch Changed() => Patch.Widgets(Totals(), Entries());

    private WeekTotals Totals() => new(View.WaitingMinutes, View.ApprovedMinutes, View.Paging.Total, HasRows: View.Rows.Count > 0);

    private WeekEntries Entries() => new(Week, View.Rows, View.Paging);
}

/// <summary>The totals of every page of the week. They stay empty while the list has no rows.</summary>
internal sealed partial record WeekTotals(int WaitingMinutes, int ApprovedMinutes, long Entries, bool HasRows) : Component
{
    public override Key? Key => "time-summary";

    protected override Widget Build() => Container(child: !HasRows ? null : Shell.Kpis([
        Shell.Kpi(TimeText.Length(WaitingMinutes), "Waiting for approval", "waiting"),
        Shell.Kpi(TimeText.Length(ApprovedMinutes), "Approved", "approved"),
        Shell.Kpi(Entries.ToString(CultureInfo.InvariantCulture), Entries == 1 ? "Entry" : "Entries"),
    ]));
}

/// <summary>One page of the week's entries under a heading for each day, with a button for each one that the viewer can approve.</summary>
internal sealed partial record WeekEntries(ListTime Week, IReadOnlyList<TimeEntryView> Entries, Paging Paging) : Component
{
    public override Key? Key => "time-list";

    protected override Widget Build() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children: [
        Entries.Count == 0
            ? Text("Nobody has recorded time for this week in the units that you can read. Open a worker to record some.", TextStyle.Muted)
            : null,
        .. Entries.GroupBy(entry => entry.Worked.Day).Select(Day),
        Shell.Pages(Paging, page => Week with { Page = page }),
    ]);

    private Widget Day(IGrouping<DateOnly, TimeEntryView> day) => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        Heading(HeadingLevel.H2, TimeText.LongDay(day.Key), TextStyle.Title).Ruled(8, strong: true),
        .. day.Select(Entry),
    ]);

    private Widget Entry(TimeEntryView entry) => Row(spacing: 16, key: entry.Id, children: [
        Expanded(Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 2, children: [
            Shell.Open(new ShowTime(Week.Org, entry.WorkerId, entry.Id), entry.Worker),
            Text(entry.Unit, TextStyle.Muted),
        ])),
        Column(crossAxisAlignment: CrossAxisAlignment.End, spacing: 2, children: [
            Tabular(TimeText.Length(entry.Worked.Minutes), entry.Counted(new(Weight: FontWeight.W600))),
            Tabular(TimeText.Times(entry.Worked), entry.Counted(TextStyle.Muted)),
        ]),
        SizedBox(width: 96, child: Column(crossAxisAlignment: CrossAxisAlignment.End, children: [entry.CanApprove ? Approve(entry) : Shell.Dot(entry.Status)])),
    ]).Ruled(12, above: 12).Class("entry");

    /// <summary>The form sends the day and the page, so that the answer shows the same part of the list.</summary>
    private Widget Approve(TimeEntryView entry) => Forms.PostInline(new ApproveWorkedTime(Week.Org, entry.WorkerId, entry.Id),
        $"Approve {entry.Worker}, {TimeText.Day(entry.Worked.Day)}, {TimeText.Times(entry.Worked)}", [
            TimeForm.Revision(entry),
            HiddenInput("day", Week.Day is { } monday ? TimeText.Iso(monday) : ""),
            HiddenInput("page", Paging.Page.ToString(CultureInfo.InvariantCulture)),
            SubmitButton("Approve", ButtonVariant.Outline),
        ]);
}

/// <summary>What the list and the page of an entry both need.</summary>
internal static class TimeEntries
{
    /// <summary>Voided time is struck through, because it never counts.</summary>
    public static TextStyle Counted(this TimeEntryView entry, TextStyle style) =>
        entry.Status != TimeState.Voided ? style : style with { Color = Colors.InkMuted, Decoration = TextDecoration.LineThrough };
}
