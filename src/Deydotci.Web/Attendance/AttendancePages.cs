using System.Globalization;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;
using Deydotci.Web.Workforce;

namespace Deydotci.Web.Attendance;

/// <summary>One week of time in the units where the viewer can read it.</summary>
public sealed record TimePage(TimeView View) : Page
{
    public override string Title => $"Attendance of {View.Context.Name} · deydotci";

    private string Org => View.Context.Id;

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Attendance, [
        Shell.Section($"Week of {TimeForm.Day(View.Monday)}", [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                Shell.Go(new ListTime(Org, View.Monday.AddDays(-7)), "Previous week"),
                Shell.Go(new ListTime(Org, View.Monday.AddDays(7)), "Next week"),
            ]),
            Text($"Approved: {TimeForm.Length(View.ApprovedMinutes)}").Class("approved"),
            Text($"Waiting for approval: {TimeForm.Length(View.WaitingMinutes)}").Class("waiting"),
            View.Rows.Count == 0 ? Text("Nobody has recorded time for this week in the units that you can read.", TextStyle.Muted) : DataList(View.Rows, [
                new("Worker", entry => Shell.Go(new ShowTime(Org, entry.WorkerId, entry.Id), entry.Worker)) { Width = ColumnWidth.Flex() },
                new("Unit", entry => Text(entry.Unit)) { Width = ColumnWidth.Flex() },
                new("Day", entry => Text(TimeForm.Day(entry.Worked.Day))),
                new("Times", entry => Text(TimeForm.Times(entry.Worked))),
                new("Worked", entry => Tabular(TimeForm.Length(entry.Worked.Minutes))),
                new("Status", entry => entry.CanApprove ? Approve(entry) : Shell.Dot(entry.Status)),
            ], entry => entry.Id),
            Shell.Pages(View.Paging, page => new ListTime(Org, View.Monday, page)),
        ], "Record time from a worker's page. Only approved time can be paid."),
    ]);

    private Widget Approve(TimeEntryView entry) => Forms.PostInline(new ApproveWorkedTime(Org, entry.WorkerId, entry.Id),
        $"Approve {entry.Worker}, {TimeForm.Day(entry.Worked.Day)}, {TimeForm.Times(entry.Worked)}", [
            SubmitButton("Approve", ButtonVariant.Outline),
            TimeForm.Revision("approve" + entry.Id, entry),
            Forms.Hidden("approve" + entry.Id, "day", TimeForm.Iso(View.Monday)),
            Forms.Hidden("approve" + entry.Id, "page", View.Paging.Page.ToString(CultureInfo.InvariantCulture)),
        ]);
}

/// <summary>One entry, everything that happened to it, and the forms that the viewer may use.</summary>
public sealed record TimeEntryPage(TimeDetailView View) : Page
{
    public override string Title => $"Time of {View.Entry.Worker} · deydotci";

    private string Org => View.Context.Id;
    private TimeEntryView Entry => View.Entry;

    protected override Widget Scaffold() => Shell.Organisation(View.Context, Area.Attendance, [
        Shell.Section($"{Entry.Worker}, {TimeForm.Day(Entry.Worked.Day)}", [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
                Expanded(Text(Describe(Entry.Worked))),
                Shell.Dot(Entry.Status),
            ]),
            Text($"{View.Employer}, in {Entry.Unit}", TextStyle.Muted),
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                Shell.Go(new ListTime(Org, Entry.Worked.Day), "All time of this week"),
                Shell.Go(new ShowWorker(Org, Entry.WorkerId), "Worker"),
            ]),
            !Entry.CanApprove ? null : Forms.PostInline(new ApproveWorkedTime(Org, Entry.WorkerId, Entry.Id), "Approve this time", [
                SubmitButton("Approve"),
                TimeForm.Revision("approve", Entry),
            ]),
            !Entry.CanChange ? null : Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 8, children: [
                new Fold("Correct this time", "change", Forms.Post(new CorrectWorkedTime(Org, Entry.WorkerId, Entry.Id), "Correct this time", [
                    .. TimeForm.Fields("correct", Entry.Worked),
                    Forms.Choice("correct", "Reason", "reason", Enum.GetValues<TimeCorrection>()),
                    TimeForm.Revision("correct", Entry),
                    Entry.Status == TimeState.Approved ? Text("A corrected entry needs approval again.", TextStyle.Muted) : null,
                    Forms.Submit("Correct time"),
                ])),
                new Fold("Void this time", "change", Forms.Post(new VoidWorkedTime(Org, Entry.WorkerId, Entry.Id), "Void this time", [
                    Forms.Choice("void", "Reason", "reason", Enum.GetValues<TimeVoiding>()),
                    TimeForm.Revision("void", Entry),
                    Text("Voided time never counts again. Record it again if it was worked.", TextStyle.Muted),
                    Forms.Submit("Void time"),
                ])),
            ]),
        ]),
        Shell.Section("What happened", [
            DataList(View.Changes, [
                new("Time (UTC)", change => Tabular(change.At.UtcDateTime.ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture))),
                new("Member", change => Text(change.Member)) { Width = ColumnWidth.Flex() },
                new("Change", change => Text(Labels.Of(change.Kind) + (change.Reason == TimeChangeReason.None ? "" : $": {Labels.Of(change.Reason)}"))) { Width = ColumnWidth.Flex() },
                new("Time worked", change => Text(change.Worked is { } worked ? $"{TimeForm.Day(worked.Day)}, {Describe(worked)}" : "")) { Width = ColumnWidth.Flex(2) },
            ]).Class("changes"),
        ]),
    ]);

    private static string Describe(WorkedView worked) =>
        $"{TimeForm.Times(worked)} in {worked.TimeZone}, {(worked.BreakMinutes == 0 ? "no break" : $"{worked.BreakMinutes} min break")}, {TimeForm.Length(worked.Minutes)} worked";
}
