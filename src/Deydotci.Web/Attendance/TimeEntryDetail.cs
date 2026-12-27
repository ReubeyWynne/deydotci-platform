using System.Globalization;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Attendance;

/// <summary>The time of one entry with its facts, actions and history. The buttons open the forms of <c>TimeEntryForms.cs</c>.</summary>
internal sealed partial record TimeEntryDetail(ShowTime Address, TimeEntryView Entry, string Employer, IReadOnlyList<TimeChangeView> Changes) : Component
{
    public override Key? Key => "time-detail-body";

    protected override Widget Build() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 28, children: [
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 10, children: [
            Times(),
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 16, children: [
                Tabular($"{TimeText.Length(Entry.Worked.Minutes)} worked"),
                Shell.Dot(Entry.Status),
            ]),
        ]),
        AutoGrid(140, spacing: 24, runSpacing: 16, children: [
            Fact("Break", TimeText.Break(Entry.Worked)),
            Fact("Unit", Entry.Unit),
            Fact("Employer", Employer),
            Fact("Time zone", Entry.Worked.TimeZone),
        ]).Ruled(16),
        Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
            Entry.CanApprove ? Approve() : null,
            Entry.CanChange ? Button("Correct", variant: ButtonVariant.Outline, command: Command.ShowModal(CorrectTimeForm.Drawer)) : null,
            Entry.CanChange ? Button("Void", variant: ButtonVariant.Ghost, command: Command.ShowModal(VoidTimeForm.Dialog)) : null,
        ]),
        new TimeHistory(Changes),
    ]);

    /// <summary>A method of its own, because the compiled template of <see cref="Build"/> would write the two classes in another order.</summary>
    private Widget Times() => Tabular(TimeText.Times(Entry.Worked), Entry.Counted(TextStyle.Display)).Class("ui-heading");

    private Widget Approve() => Forms.PostInline(new ApproveWorkedTime(Address.Org, Address.Worker, Address.Entry), "Approve this time", [
        SubmitButton("Approve"),
        TimeForm.Revision(Entry),
    ]);

    private static Widget Fact(string label, string value) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 2, children: [Text(label, TextStyle.Muted), Text(value)]);
}

/// <summary>Every change to an entry, newest first. It receives them oldest first.</summary>
internal sealed partial record TimeHistory(IReadOnlyList<TimeChangeView> Changes) : Component
{
    protected override Widget Build() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
        Heading(HeadingLevel.H2, "History", TextStyle.Title).Ruled(8, strong: true),
        .. Changes.Reverse().Select(Change),
    ]).Class("changes");

    private static Widget Change(TimeChangeView change) => Wrap(spacing: 24, runSpacing: 3, alignment: MainAxisAlignment.SpaceBetween, children: [
        Text(What(change)).Class("change-what"),
        Tabular(change.At.UtcDateTime.ToString("d MMM yyyy, HH:mm 'UTC'", CultureInfo.InvariantCulture), TextStyle.Muted),
        change.Worked is { } worked ? Tabular(Set(worked), TextStyle.Muted) : null,
    ]).Ruled(12, above: 12);

    private static string What(TimeChangeView change) =>
        $"{Labels.Of(change.Kind)} by {change.Member}{(change.Reason == TimeChangeReason.None ? "" : $": {Labels.Of(change.Reason).ToLowerInvariant()}")}";

    /// <summary>The time that a recording or a correction set.</summary>
    private static string Set(WorkedView worked) =>
        $"{TimeText.Day(worked.Day)}, {TimeText.Times(worked)}, {(worked.BreakMinutes == 0 ? "no" : TimeText.Length(worked.BreakMinutes))} break";
}
