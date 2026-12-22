using System.Globalization;
using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Attendance;

/// <summary>The fields that recording and correcting share, and how the pages write times.</summary>
internal static class TimeForm
{
    /// <summary>The suggestion for a new entry, until locations bring a time zone of their own.</summary>
    private const string UsualTimeZone = "Europe/London";

    public static IReadOnlyList<Widget> Fields(string key, WorkedView? worked = null) =>
    [
        Forms.Input(key, "Day", "day", worked is null ? null : Iso(worked.Day), type: InputType.Date),
        Forms.Input(key, "Start", "start", worked is null ? null : Clock(worked.Start), type: InputType.Time),
        Forms.Input(key, "End", "end", worked is null ? null : Clock(worked.End), type: InputType.Time, hint: "An end that is earlier than the start is on the next day."),
        Forms.Input(key, "Break in minutes", "break", (worked?.BreakMinutes ?? 0).ToString(CultureInfo.InvariantCulture)),
        Forms.Input(key, "Time zone", "zone", worked?.TimeZone ?? UsualTimeZone),
        Forms.Choice(key, "If the clocks went back and the time came twice", "repeated", Enum.GetValues<RepeatedTime>()),
    ];

    public static TimesWorked Read(FormInput form) => new()
    {
        Day = form.RequiredDate("day"), Start = form.Time("start"), End = form.Time("end"), TimeZone = form.Text("zone"),
        BreakMinutes = form.Number("break") ?? 0, Repeated = form.Choice<RepeatedTime>("repeated"),
    };

    /// <summary>The revision that the page showed, so that nobody changes or approves something that they haven't seen.</summary>
    public static int Revision(this FormInput form) => form.Number("revision") ?? throw new RefusedException("The form has an invalid number.");

    public static Widget Revision(string key, TimeEntryView entry) => Forms.Hidden(key, "revision", entry.Revision.ToString(CultureInfo.InvariantCulture));

    public static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Day(DateOnly day) => day.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture);

    public static string Clock(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Times(WorkedView worked) => $"{Clock(worked.Start)} to {Clock(worked.End)}{(worked.End <= worked.Start ? " the next day" : "")}";

    public static string Length(int minutes) => $"{minutes / 60} h {minutes % 60:00} min";
}
