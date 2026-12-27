using System.Globalization;

namespace Deydotci.Web.Attendance;

/// <summary>How the pages write days, times and lengths of time.</summary>
internal static class TimeText
{
    /// <summary>A day as a form sends it.</summary>
    public static string Iso(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public static string Day(DateOnly day) => day.ToString("ddd d MMM yyyy", CultureInfo.InvariantCulture);

    public static string Clock(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    public static string Times(WorkedView worked) => $"{Clock(worked.Start)} to {Clock(worked.End)}{(worked.End <= worked.Start ? " next day" : "")}";

    /// <summary>The whole day, for a heading.</summary>
    public static string LongDay(DateOnly day) => day.ToString("dddd d MMMM", CultureInfo.InvariantCulture);

    public static string Week(DateOnly monday)
    {
        var sunday = monday.AddDays(6);
        var start = monday.ToString(monday.Year != sunday.Year ? "d MMMM yyyy" : monday.Month != sunday.Month ? "d MMMM" : "%d", CultureInfo.InvariantCulture);
        return $"{start} to {sunday.ToString("d MMMM yyyy", CultureInfo.InvariantCulture)}";
    }

    public static string Break(WorkedView worked) => worked.BreakMinutes == 0 ? "None" : Length(worked.BreakMinutes);

    public static string Length(int minutes) => minutes % 60 == 0 ? $"{minutes / 60} h" : minutes < 60 ? $"{minutes} min" : $"{minutes / 60} h {minutes % 60} min";
}
