using System.Globalization;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Attendance;

/// <summary>The fields that recording and correcting share.</summary>
internal static class TimeForm
{
    /// <summary>The suggestion for a new entry, until locations bring a time zone of their own.</summary>
    private const string UsualTimeZone = "Europe/London";

    /// <summary>The time zone and a change of the clocks rarely need an answer, so they stay folded away.</summary>
    public static Widget Fields(string key, WorkedView? worked = null) => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 12, children: [
        Pair(Forms.Input(key, "Day", "day", worked is null ? null : TimeText.Iso(worked.Day), type: InputType.Date),
            Forms.Input(key, "Break in minutes", "break", (worked?.BreakMinutes ?? 0).ToString(CultureInfo.InvariantCulture), type: InputType.Number)),
        Pair(Forms.Input(key, "Start", "start", worked is null ? null : TimeText.Clock(worked.Start), type: InputType.Time),
            Forms.Input(key, "End", "end", worked is null ? null : TimeText.Clock(worked.End), type: InputType.Time)),
        Text("For a night shift, enter the day on which it began.", TextStyle.Muted),
        new Fold("Time zone and clock changes", key + "zone", Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 12, children: [
            Forms.Input(key, "Time zone", "zone", worked?.TimeZone ?? UsualTimeZone),
            Forms.Choice(key, "If the clocks went back and the time came twice", "repeated", Enum.GetValues<RepeatedTime>()),
        ])),
    ]);

    private static Widget Pair(Widget first, Widget second) =>
        Row(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 16, children: [Expanded(first), Expanded(second)]);

    public static TimesWorked Read(FormInput form) => new()
    {
        Day = form.RequiredDate("day"), Start = form.Time("start"), End = form.Time("end"), TimeZone = form.Text("zone"),
        BreakMinutes = form.Number("break") ?? 0, Repeated = form.Choice<RepeatedTime>("repeated"),
    };

    /// <summary>The revision that the page showed, so that nobody changes or approves something that they haven't seen.</summary>
    public static int Revision(this FormInput form) => form.Number("revision") ?? throw new RefusedException("The form has an invalid number.");

    public static Widget Revision(TimeEntryView entry) => HiddenInput("revision", entry.Revision.ToString(CultureInfo.InvariantCulture));
}
