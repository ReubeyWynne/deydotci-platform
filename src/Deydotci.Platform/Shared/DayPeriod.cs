namespace Deydotci.Platform.Shared;

/// <summary>
/// Whole calendar days from <see cref="FirstDay"/> to <see cref="LastDay"/>, both included, as contracts and people state
/// them. A missing last day means that no end is known. <see cref="EffectivePeriod"/> holds instants instead.
/// </summary>
public readonly record struct DayPeriod
{
    public static readonly DateOnly Earliest = new(1900, 1, 1);
    public static readonly DateOnly Latest = new(2199, 12, 31);

    public DayPeriod(DateOnly firstDay, DateOnly? lastDay = null)
    {
        if (firstDay < Earliest || firstDay > Latest || lastDay > Latest)
            throw new InvalidCommandException($"A date must be from {Earliest.Year} to {Latest.Year}.");
        if (lastDay < firstDay)
            throw new InvalidCommandException("The last day can't be before the first day.");
        FirstDay = firstDay;
        LastDay = lastDay;
    }

    public DateOnly FirstDay { get; init; }
    public DateOnly? LastDay { get; init; }

    public bool Contains(DateOnly day) => day >= FirstDay && !HasEndedBy(day);

    /// <summary>Whether the last day is before the given day.</summary>
    public bool HasEndedBy(DateOnly day) => LastDay < day;

    public bool Overlaps(DayPeriod other) => !HasEndedBy(other.FirstDay) && !other.HasEndedBy(FirstDay);
}

public static class Days
{
    /// <summary>The calendar day in UTC. Locations will bring their own time zones.</summary>
    public static DateOnly ToDay(this DateTimeOffset instant) => DateOnly.FromDateTime(instant.UtcDateTime);
}
