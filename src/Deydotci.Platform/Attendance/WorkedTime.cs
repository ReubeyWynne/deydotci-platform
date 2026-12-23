using System.Text.Json.Serialization;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Attendance;

/// <summary>Which of the two to use, when the clocks went back and a time came twice. Every other time came once.</summary>
public enum RepeatedHour { Once, First, Second }

/// <summary>
/// Worked time as a person states it, on the clock of one time zone. An end that isn't later than the start is on the next
/// day, so an entry is always shorter than a day.
/// </summary>
public readonly record struct ClockTimes(DateOnly Day, TimeOnly Start, TimeOnly End, string TimeZone, int BreakMinutes, RepeatedHour Repeated = RepeatedHour.Once);

/// <summary>
/// Worked time as two instants, with the time zone in which the person read the clock. <see cref="Day"/> is the calendar
/// day of the start in that zone. A night shift therefore belongs to the day on which it began.
/// </summary>
public record WorkedTime(DateOnly Day, DateTimeOffset Start, DateTimeOffset End, string TimeZone, int BreakMinutes)
{
    /// <summary>The time between the instants without the break, so a change of the clocks is already counted.</summary>
    [JsonIgnore] public int Minutes => (int)(End - Start).TotalMinutes - BreakMinutes;

    [JsonIgnore] public TimeOnly StartsAt => OnTheClock(Start);
    [JsonIgnore] public TimeOnly EndsAt => OnTheClock(End);

    /// <summary>Two entries that only touch don't overlap.</summary>
    public bool Overlaps(DateTimeOffset start, DateTimeOffset end) => Start < end && start < End;

    public static WorkedTime From(ClockTimes times, DateTimeOffset now)
    {
        _ = new DayPeriod(times.Day);
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(times.TimeZone.Trim(), out var zone) || !zone.HasIanaId)
            throw new InvalidCommandException("Enter a time zone by its full name, such as Europe/London.");
        if (times.Start.Ticks % TimeSpan.TicksPerMinute != 0 || times.End.Ticks % TimeSpan.TicksPerMinute != 0)
            throw new InvalidCommandException("Enter times in whole minutes.");
        if (times.Start == times.End)
            throw new InvalidCommandException("The end must differ from the start.");
        var start = Instant(times.Day.ToDateTime(times.Start), zone, times.Repeated);
        var end = Instant((times.End < times.Start ? times.Day.AddDays(1) : times.Day).ToDateTime(times.End), zone, times.Repeated);
        if (end <= start)
            throw new InvalidCommandException("The end must be after the start.");
        if (end > now)
            throw new InvalidCommandException("Time can be recorded only after it was worked.");
        var worked = new WorkedTime(times.Day, start, end, zone.Id, times.BreakMinutes);
        if (times.BreakMinutes < 0 || worked.Minutes <= 0)
            throw new InvalidCommandException("The break must be shorter than the time between start and end.");
        return worked;
    }

    private TimeOnly OnTheClock(DateTimeOffset instant) =>
        TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.FindSystemTimeZoneById(TimeZone)).DateTime);

    /// <summary>Refuses a time that the clocks skipped, and one that came twice unless the person says which. A guess could pay an hour too much or too little.</summary>
    private static DateTimeOffset Instant(DateTime local, TimeZoneInfo zone, RepeatedHour repeated)
    {
        if (zone.IsInvalidTime(local))
            throw new InvalidCommandException($"The clocks went forward on {local:yyyy-MM-dd}, so {local:HH:mm} didn't exist in {zone.Id}.");
        if (!zone.IsAmbiguousTime(local)) return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
        // The first of the two has the larger offset, because summer time still applied.
        var offsets = zone.GetAmbiguousTimeOffsets(local);
        return new DateTimeOffset(local, repeated switch
        {
            RepeatedHour.First => offsets.Max(),
            RepeatedHour.Second => offsets.Min(),
            _ => throw new InvalidCommandException($"The clocks went back on {local:yyyy-MM-dd}, so {local:HH:mm} came twice. Choose the first or the second."),
        }).ToUniversalTime();
    }
}
