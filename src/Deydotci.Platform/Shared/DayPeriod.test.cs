using System;
using System.Linq;
using Xunit;

namespace Deydotci.Platform.Shared;

[Verifies(typeof(DayPeriod)), Verifies(typeof(Days))]
public class DayPeriodTests
{
    private static readonly DateOnly Monday = new(2026, 1, 5);

    [Fact]
    public void BothDaysBelongToThePeriod()
    {
        var week = new DayPeriod(Monday, Monday.AddDays(4));
        Assert.Equal([false, true, true, false], new[] { -1, 0, 4, 5 }.Select(offset => week.Contains(Monday.AddDays(offset))));
        Assert.True(week.Overlaps(new(Monday.AddDays(4))));
        Assert.False(week.Overlaps(new(Monday.AddDays(5))));
        Assert.False(new DayPeriod(Monday.AddDays(5)).Overlaps(week));
        Assert.True(new DayPeriod(Monday).Overlaps(new(Monday.AddYears(50))));
    }

    [Fact]
    public void RejectsAnEndBeforeTheStartAndADateThatIsProbablyATypingError()
    {
        Assert.Equal(Monday, new DayPeriod(Monday, Monday).LastDay);
        foreach (var (first, last) in new (DateOnly, DateOnly?)[] { (Monday, Monday.AddDays(-1)), (new(202, 1, 5), null), (new(2206, 1, 5), null), (Monday, DateOnly.MaxValue) })
            Assert.Throws<InvalidCommandException>(() => new DayPeriod(first, last));
    }

    [Fact]
    public void AnInstantFallsOnItsDayInUtc() =>
        Assert.Equal(Monday, new DateTimeOffset(2026, 1, 6, 1, 0, 0, TimeSpan.FromHours(2)).ToDay());
}
