using System.Globalization;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;
using Deydotci.Web.Workforce;

namespace Deydotci.Web.Attendance;

/// <summary>One week of time in the units where the viewer can read it, rendered as a warm editorial ledger.</summary>
public sealed record TimePage(TimeView View) : Page, IOrganisationPage
{
    public override string Title => $"Attendance of {View.Context.Name} · deydotci";
    public OrganisationContext Context => View.Context;
    public Area Area => Area.Attendance;

    private string Org => View.Context.Id;

    protected override Widget Scaffold() => Shell.Content(
        [
            Summary(),
            Entries(),
        ],
        heading: TimeForm.Week(View.Monday),
        subtitle: "Recorded and approved time for the units in your scope.",
        actions: [
            GoButton(new ListTime(Org, View.Monday.AddDays(-7)), "Previous"),
            GoButton(new ListTime(Org), "This week"),
            GoButton(new ListTime(Org, View.Monday.AddDays(7)), "Next"),
        ]);

    internal Widget Summary() => Container(key: "time-summary", child:
        View.Rows.Count == 0 ? null : Shell.Kpis([
            Shell.Kpi(TimeForm.Length(View.WaitingMinutes), "Waiting for approval", "waiting"),
            Shell.Kpi(TimeForm.Length(View.ApprovedMinutes), "Approved", "approved"),
            Shell.Kpi(View.Paging.Total.ToString(CultureInfo.InvariantCulture), View.Paging.Total == 1 ? "Entry" : "Entries"),
        ]));

    internal Widget Entries() => Column(key: "time-list", crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children: [
        View.Rows.Count == 0
            ? Text("Nobody has recorded time for this week in the units that you can read. Open a worker to record some.", TextStyle.Muted)
            : null,
        .. View.Rows.GroupBy(entry => entry.Worked.Day).Select(day => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Heading(HeadingLevel.H2, TimeForm.LongDay(day.Key), TextStyle.Title).Ruled(8, strong: true),
            .. day.Select(Entry),
        ])),
        Shell.Pages(View.Paging, page => new ListTime(Org, View.Monday, page)),
    ]);

    private Widget Entry(TimeEntryView entry) => Row(spacing: 16, key: entry.Id, children: [
        Expanded(Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 2, children: [
            Shell.Open(new ShowTime(Org, entry.WorkerId, entry.Id), entry.Worker),
            Text(entry.Unit, TextStyle.Muted),
        ])),
        Column(crossAxisAlignment: CrossAxisAlignment.End, spacing: 2, children: [
            Tabular(TimeForm.Length(entry.Worked.Minutes), Counted(entry, new(Weight: FontWeight.W600))),
            Tabular(TimeForm.Times(entry.Worked), Counted(entry, TextStyle.Muted)),
        ]),
        SizedBox(width: 96, child: Column(crossAxisAlignment: CrossAxisAlignment.End, children: [entry.CanApprove ? Approve(entry) : Shell.Dot(entry.Status)])),
    ]).Ruled(12, above: 12).Class("entry");

    /// <summary>Voided time is struck through, because it never counts.</summary>
    internal static TextStyle Counted(TimeEntryView entry, TextStyle style) =>
        entry.Status != TimeState.Voided ? style : style with { Color = Colors.InkMuted, Decoration = TextDecoration.LineThrough };

    private Widget Approve(TimeEntryView entry) => Forms.PostInline(new ApproveWorkedTime(Org, entry.WorkerId, entry.Id),
        $"Approve {entry.Worker}, {TimeForm.Day(entry.Worked.Day)}, {TimeForm.Times(entry.Worked)}", [
            TimeForm.Revision(entry),
            HiddenInput("day", TimeForm.Iso(View.Monday)),
            HiddenInput("page", View.Paging.Page.ToString(CultureInfo.InvariantCulture)),
            SubmitButton("Approve", ButtonVariant.Outline),
        ]);
}

/// <summary>One entry, what the viewer may do with it, and its chronological history. Dialogs live outside morphed regions.</summary>
public sealed record TimeEntryPage(TimeDetailView View) : Page, IOrganisationPage
{
    public const string CorrectDrawer = "correct-time";
    public const string VoidDialog = "void-time";

    public override string Title => $"Time of {View.Entry.Worker} · deydotci";
    public OrganisationContext Context => View.Context;
    public Area Area => Area.Attendance;

    private string Org => View.Context.Id;
    private TimeEntryView Entry => View.Entry;

    protected override Widget Scaffold() => Shell.Content(
        [
            DetailBody(),
        ],
        heading: $"{Entry.Worker}, {TimeForm.LongDay(Entry.Worked.Day)}",
        breadcrumb: Go(new ListTime(Org, Entry.Worked.Day), "Back to the week"),
        actions: [
            GoButton(new ShowWorker(Org, Entry.WorkerId), "Open worker"),
        ],
        overlays: [
            !Entry.CanChange ? null : Shell.Drawer(CorrectDrawer, "Correct this time", CorrectForm()),
            !Entry.CanChange ? null : CompactDialog(VoidDialog, "Void this time", VoidForm()).Attr("role", "alertdialog"),
        ]);

    /// <summary>What a correction, an approval or a voiding changes on this page.</summary>
    internal Patch Changed() => Patch.Widgets(DetailBody(), CorrectForm(), VoidForm());

    internal Widget DetailBody() => Column(key: "time-detail-body", crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 28, children: [
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 10, children: [
            Tabular(TimeForm.Times(Entry.Worked), TimePage.Counted(Entry, TextStyle.Display)).Class("ui-heading"),
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 16, children: [
                Tabular($"{TimeForm.Length(Entry.Worked.Minutes)} worked"),
                Shell.Dot(Entry.Status),
            ]),
        ]),
        AutoGrid(140, spacing: 24, runSpacing: 16, children: [
            Fact("Break", TimeForm.Break(Entry.Worked)),
            Fact("Unit", Entry.Unit),
            Fact("Employer", View.Employer),
            Fact("Time zone", Entry.Worked.TimeZone),
        ]).Ruled(16),
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            !Entry.CanApprove ? null : Forms.PostInline(new ApproveWorkedTime(Org, Entry.WorkerId, Entry.Id), "Approve this time", [
                SubmitButton("Approve"),
                TimeForm.Revision(Entry),
            ]),
            !Entry.CanChange ? null : Button("Correct", variant: ButtonVariant.Outline, command: Command.ShowModal(CorrectDrawer)),
            !Entry.CanChange ? null : Button("Void", variant: ButtonVariant.Ghost, command: Command.ShowModal(VoidDialog)),
        ]),
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Heading(HeadingLevel.H2, "History", TextStyle.Title).Ruled(8, strong: true),
            .. View.Changes.Reverse().Select(Change),
        ]).Class("changes"),
    ]);

    internal Widget CorrectForm() => Container(key: "correct-time-form", child: !Entry.CanChange ? null :
        Forms.Post(new CorrectWorkedTime(Org, Entry.WorkerId, Entry.Id), "Correct this time", [
            TimeForm.Fields("correct", Entry.Worked),
            Forms.Choice("correct", "Reason", "reason", Enum.GetValues<TimeCorrection>()),
            TimeForm.Revision(Entry),
            Entry.Status == TimeState.Approved ? Text("The corrected time needs approval again.", TextStyle.Muted) : null,
            Forms.Submit("Save correction"),
        ], formKey: CorrectDrawer));

    internal Widget VoidForm() => Container(key: "void-time-form", child: !Entry.CanChange ? null :
        Forms.Post(new VoidWorkedTime(Org, Entry.WorkerId, Entry.Id), "Void this time", [
            Text("Voided time never counts again. If it was worked after all, record it again."),
            Forms.Choice("void", "Reason", "reason", Enum.GetValues<TimeVoiding>()),
            TimeForm.Revision(Entry),
            Row(mainAxisAlignment: MainAxisAlignment.End, spacing: 8, children: [
                Button("Cancel", variant: ButtonVariant.Outline, command: Command.Close(VoidDialog)).Attr("autofocus"),
                SubmitButton("Void time", ButtonVariant.Danger),
            ]),
        ], formKey: VoidDialog));

    private static Widget Fact(string label, string value) => Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 2, children: [Text(label, TextStyle.Muted), Text(value)]);

    private static Widget Change(TimeChangeView change) => Wrap(spacing: 24, runSpacing: 3, alignment: MainAxisAlignment.SpaceBetween, children: [
        Text($"{Labels.Of(change.Kind)} by {change.Member}{(change.Reason == TimeChangeReason.None ? "" : $": {Labels.Of(change.Reason).ToLowerInvariant()}")}").Class("change-what"),
        Tabular(change.At.UtcDateTime.ToString("d MMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture), TextStyle.Muted),
        change.Worked is not { } worked ? null
            : Tabular($"{TimeForm.Day(worked.Day)}, {TimeForm.Times(worked)}, {(worked.BreakMinutes == 0 ? "no" : TimeForm.Length(worked.BreakMinutes))} break", TextStyle.Muted),
    ]).Ruled(12, above: 12);
}
