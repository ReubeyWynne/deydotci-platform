using System.Globalization;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;
using Deydotci.Web.Workforce;

namespace Deydotci.Web.Attendance;

/// <summary>One week of time in the units where the viewer can read it, day by day.</summary>
public sealed record TimePage(TimeView View) : Page
{
    public override string Title => $"Attendance of {View.Context.Name} · deydotci";

    private string Org => View.Context.Id;

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Attendance, [
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 16, children: [
            Expanded(Headline(TimeForm.Week(View.Monday))),
            Shell.Go(new ListTime(Org, View.Monday.AddDays(-7)), "Previous"),
            Shell.Go(new ListTime(Org, View.Monday.AddDays(7)), "Next"),
        ]),
        View.Rows.Count == 0
            ? Text("Nobody has recorded time for this week in the units that you can read. Open a worker to record some.", TextStyle.Muted)
            : Row(spacing: 40, children: [Figure("Waiting for approval", View.WaitingMinutes, "waiting"), Figure("Approved", View.ApprovedMinutes, "approved")]),
        .. View.Rows.GroupBy(entry => entry.Worked.Day).Select(day => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Heading(HeadingLevel.H2, TimeForm.LongDay(day.Key), TextStyle.Title).Class("day-title"),
            .. day.Select(Entry),
        ])),
        Shell.Pages(View.Paging, page => new ListTime(Org, View.Monday, page)),
    ], heading: null);

    private static Widget Figure(string label, int minutes, string name) => Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 2, children: [
        Tabular(TimeForm.Length(minutes)).Class("figure"),
        Text(label, TextStyle.Muted),
    ]).Class(name);

    private Widget Entry(TimeEntryView entry) => Row(children: [
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 2, children: [
            Shell.Go(new ShowTime(Org, entry.WorkerId, entry.Id), entry.Worker).Class("plain entry-name"),
            Text(entry.Unit, TextStyle.Muted),
        ]),
        Tabular(TimeForm.Times(entry.Worked)).Class("entry-times"),
        Tabular(TimeForm.Length(entry.Worked.Minutes)).Class("entry-hours"),
        Column(crossAxisAlignment: CrossAxisAlignment.End, children: [entry.CanApprove ? Approve(entry) : Shell.Dot(entry.Status)]).Class("entry-action"),
    ], key: entry.Id).Class(entry.Status == TimeState.Voided ? "entry voided" : "entry");

    private Widget Approve(TimeEntryView entry) => Forms.PostInline(new ApproveWorkedTime(Org, entry.WorkerId, entry.Id),
        $"Approve {entry.Worker}, {TimeForm.Day(entry.Worked.Day)}, {TimeForm.Times(entry.Worked)}", [
            TimeForm.Revision("approve" + entry.Id, entry),
            Forms.Hidden("approve" + entry.Id, "day", TimeForm.Iso(View.Monday)),
            Forms.Hidden("approve" + entry.Id, "page", View.Paging.Page.ToString(CultureInfo.InvariantCulture)),
            SubmitButton("Approve", ButtonVariant.Outline),
        ]);
}

/// <summary>One entry, what the viewer may do with it, and everything that happened to it.</summary>
public sealed record TimeEntryPage(TimeDetailView View) : Page
{
    private const string Correct = "correct-time", Void = "void-time";

    public override string Title => $"Time of {View.Entry.Worker} · deydotci";

    private string Org => View.Context.Id;
    private TimeEntryView Entry => View.Entry;

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Attendance, [
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 6, children: [
            Shell.Go(new ListTime(Org, Entry.Worked.Day), "Back to the week"),
            Headline($"{Entry.Worker}, {TimeForm.LongDay(Entry.Worked.Day)}"),
        ]),
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 8, children: [
            Tabular(TimeForm.Times(Entry.Worked)).Class(Entry.Status == TimeState.Voided ? "hero voided" : "hero"),
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 16, children: [
                Text($"{TimeForm.Length(Entry.Worked.Minutes)} worked"),
                Shell.Dot(Entry.Status),
            ]),
        ]),
        Row(children: [
            Fact("Break", TimeForm.Break(Entry.Worked)),
            Fact("Unit", Entry.Unit),
            Fact("Employer", View.Employer),
            Fact("Time zone", Entry.Worked.TimeZone),
        ]).Class("facts"),
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            !Entry.CanApprove ? null : Forms.PostInline(new ApproveWorkedTime(Org, Entry.WorkerId, Entry.Id), "Approve this time", [
                SubmitButton("Approve"),
                TimeForm.Revision("approve", Entry),
            ]),
            !Entry.CanChange ? null : Button("Correct", variant: ButtonVariant.Outline, command: Command.ShowModal(Correct)),
            !Entry.CanChange ? null : Button("Void", variant: ButtonVariant.Ghost, command: Command.ShowModal(Void)),
            Expanded(SizedBox()),
            Shell.Go(new ShowWorker(Org, Entry.WorkerId), "Open worker"),
        ]),
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
            Heading(HeadingLevel.H2, "History", TextStyle.Title).Class("day-title"),
            .. View.Changes.Reverse().Select(Change),
        ]).Class("changes"),
        !Entry.CanChange ? null : Dialog(Correct, "Correct this time", Forms.Post(new CorrectWorkedTime(Org, Entry.WorkerId, Entry.Id), "Correct this time", [
            TimeForm.Fields("correct", Entry.Worked),
            Forms.Choice("correct", "Reason", "reason", Enum.GetValues<TimeCorrection>()),
            TimeForm.Revision("correct", Entry),
            Entry.Status == TimeState.Approved ? Text("The corrected time needs approval again.", TextStyle.Muted) : null,
            Forms.Submit("Save correction"),
        ])),
        !Entry.CanChange ? null : Dialog(Void, "Void this time", Forms.Post(new VoidWorkedTime(Org, Entry.WorkerId, Entry.Id), "Void this time", [
            Text("Voided time never counts again. If it was worked after all, record it again."),
            Forms.Choice("void", "Reason", "reason", Enum.GetValues<TimeVoiding>()),
            TimeForm.Revision("void", Entry),
            Row(mainAxisAlignment: MainAxisAlignment.End, children: [SubmitButton("Void time", ButtonVariant.Danger)]),
        ])),
    ], heading: null);

    private static Widget Fact(string label, string value) => Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 2, children: [Text(label, TextStyle.Muted), Text(value)]);

    private static Widget Change(TimeChangeView change) => Row(children: [
        Text($"{Labels.Of(change.Kind)} by {change.Member}{(change.Reason == TimeChangeReason.None ? "" : $": {Labels.Of(change.Reason).ToLowerInvariant()}")}").Class("change-what"),
        Tabular(change.At.UtcDateTime.ToString("d MMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture), TextStyle.Muted),
        change.Worked is not { } worked ? null
            : Tabular($"{TimeForm.Day(worked.Day)}, {TimeForm.Times(worked)}, {(worked.BreakMinutes == 0 ? "no" : TimeForm.Length(worked.BreakMinutes))} break", TextStyle.Muted).Class("change-worked"),
    ]).Class("change");
}
