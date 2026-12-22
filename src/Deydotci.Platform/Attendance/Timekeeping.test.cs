using System;
using System.Linq;
using System.Text.Json;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Workforce;
using Xunit;

namespace Deydotci.Platform.Attendance;

/// <summary>The decisions about worked time, checked without a database session.</summary>
[Verifies(typeof(Timekeeping)), Verifies(typeof(TimeContext)), Verifies(typeof(WorkedTime)), Verifies(typeof(TimeEntry))]
public class TimekeepingTests
{
    private const string London = "Europe/London";
    private static readonly DateOnly Hired = new(2026, 1, 5), Moved = new(2026, 3, 2);
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private readonly SampleChart sample = new();
    private readonly WorkerId nell = WorkerId.New();
    private readonly EmploymentId job = EmploymentId.New(), second = EmploymentId.New();
    private readonly AssignmentId north = AssignmentId.New(), south = AssignmentId.New();
    private readonly EmploymentHistory history;
    private readonly MemberAccess keeper, approver;

    public TimekeepingTests()
    {
        var by = MembershipId.New();
        // Nell moved from North to South in March, and has a second job in South.
        history = EmploymentHistory.Create(new(nell, by, SampleChart.Start)).After([
            new EmploymentStarted(job, sample.Employer, Hired, by, SampleChart.Start), new WorkerAssigned(job, north, sample.North, Hired, by, SampleChart.Start),
            new WorkerAssigned(job, south, sample.South, Moved, by, SampleChart.Start),
            new EmploymentStarted(second, sample.OtherEmployer, Hired, by, SampleChart.Start), new WorkerAssigned(second, AssignmentId.New(), sample.South, Hired, by, SampleChart.Start)]);
        keeper = Member(RoleCatalogue.Timekeeper, sample.Root);
        approver = Member(RoleCatalogue.TimeApprover, sample.Root);
    }

    private static MemberAccess Member(Role role, OrganisationUnitId unit)
    {
        var member = MemberAccess.Create(new MembershipStarted(MembershipId.New(), IdentityId.New(), "Kit", null, SampleChart.Start));
        return member.Apply(new AccessGranted(member.Membership, GrantId.New(), role.Id, AccessScope.Subtree(unit), new EffectivePeriod(SampleChart.Start), null, SampleChart.Start));
    }

    private static ClockTimes Clock(DateOnly day, string start, string end, int rest = 0, string zone = London, RepeatedHour repeated = RepeatedHour.Once) =>
        new(day, TimeOnly.Parse(start), TimeOnly.Parse(end), zone, rest, repeated);

    private static WorkedTime Worked(DateOnly day, string start, string end, int rest = 0, string zone = London, RepeatedHour repeated = RepeatedHour.Once) =>
        WorkedTime.From(Clock(day, start, end, rest, zone, repeated), Now);

    private TimeContext As(MemberAccess actor) => new(sample.Chart, actor, Now);

    private TimeRecorded? Record(WorkedTime worked, MemberAccess? actor = null, TimeEntry? existing = null, EmploymentId? employment = null, params TimeEntry[] others) =>
        Timekeeping.Record(new(sample.Organisation, (actor ?? keeper).Membership, nell, employment ?? job, existing?.Id ?? TimeEntryId.New(), default), worked, As(actor ?? keeper), history, existing, others);

    private TimeEntry Recorded(WorkedTime worked) => TimeEntry.Create(Record(worked)!);

    private object[] Correct(TimeEntry entry, WorkedTime worked, MemberAccess? actor = null, int? revision = null, params TimeEntry[] others) =>
        Timekeeping.Correct(new(sample.Organisation, (actor ?? keeper).Membership, nell, entry.Id, revision ?? entry.Revision, default, CorrectionReason.WrongTimes), worked, As(actor ?? keeper), history, entry, others);

    private object[] Approve(TimeEntry entry, MemberAccess? actor = null, int? revision = null) =>
        Timekeeping.Approve(new(sample.Organisation, (actor ?? approver).Membership, nell, entry.Id, revision ?? entry.Revision), As(actor ?? approver), entry);

    private object[] Void(TimeEntry entry, MemberAccess? actor = null, int? revision = null) =>
        Timekeeping.Void(new(sample.Organisation, (actor ?? keeper).Membership, nell, entry.Id, revision ?? entry.Revision, VoidReason.NotWorked), As(actor ?? keeper), entry);

    private static TimeEntry After(TimeEntry entry, object[] facts) => Assert.Single(facts) switch
    {
        TimeCorrected e => entry.Apply(e),
        TimeApproved e => entry.Apply(e),
        TimeVoided e => entry.Apply(e),
        var other => throw new InvalidOperationException(other.ToString()),
    };

    [Fact]
    public void ANightShiftBelongsToTheDayOnWhichItBeganAndLosesItsBreak()
    {
        var night = Worked(new(2026, 1, 12), "22:00", "06:00", 30);
        Assert.Equal((new DateOnly(2026, 1, 12), 450), (night.Day, night.Minutes));
        Assert.Equal(new DateTimeOffset(2026, 1, 13, 6, 0, 0, TimeSpan.Zero), night.End);
        // The zone decides the instants, and the clock shows the same times again.
        var auckland = Worked(new(2026, 1, 12), "09:00", "17:00", zone: "Pacific/Auckland");
        Assert.Equal(new DateTimeOffset(2026, 1, 11, 20, 0, 0, TimeSpan.Zero), auckland.Start);
        Assert.Equal((new TimeOnly(9, 0), new TimeOnly(17, 0)), (auckland.StartsAt, auckland.EndsAt));
        Assert.Equal(night, JsonSerializer.Deserialize<WorkedTime>(JsonSerializer.Serialize(night)));
    }

    [Fact]
    public void AChangeOfTheClocksChangesTheWorkedTimeAndNeverGuesses()
    {
        Assert.Equal(7 * 60, Worked(new(2026, 3, 28), "22:00", "06:00").Minutes);
        Assert.Equal(9 * 60, Worked(new(2026, 10, 24), "22:00", "06:00").Minutes);
        Assert.Contains("didn't exist", Assert.Throws<InvalidCommandException>(() => Worked(new(2026, 3, 28), "22:00", "01:30")).Message);
        Assert.Contains("came twice", Assert.Throws<InvalidCommandException>(() => Worked(new(2026, 10, 24), "22:00", "01:30")).Message);
        Assert.Equal(210, Worked(new(2026, 10, 24), "22:00", "01:30", repeated: RepeatedHour.First).Minutes);
        Assert.Equal(270, Worked(new(2026, 10, 24), "22:00", "01:30", repeated: RepeatedHour.Second).Minutes);
    }

    [Theory]
    [InlineData("09:00", "09:00", 0, London)]
    [InlineData("09:00", "10:00", 60, London)]
    [InlineData("09:00", "10:00", -1, London)]
    [InlineData("09:00:30", "10:00", 0, London)]
    [InlineData("09:00", "10:00", 0, "GMT Standard Time")]
    [InlineData("09:00", "10:00", 0, "Europe/Atlantis")]
    [InlineData("11:00", "12:01", 0, London)]
    public void RefusesTimesThatNobodyCanHaveWorked(string start, string end, int rest, string zone) =>
        Assert.Throws<InvalidCommandException>(() => Worked(new(2026, 11, 30), start, end, rest, zone));

    [Fact]
    public void AnEntryKeepsTheAssignmentOfItsDayAfterAMove()
    {
        var before = Recorded(Worked(Moved.AddDays(-1), "09:00", "17:00"));
        var after = Recorded(Worked(Moved, "09:00", "17:00"));
        Assert.Equal((north.Value, sample.North, 1), (before.AssignmentId, before.Unit, before.Revision));
        Assert.Equal((south.Value, sample.South), (after.AssignmentId, after.Unit));
        // A correction months after the move still finds North, and one to a later day finds South.
        Assert.Equal(north.Value, After(before, Correct(before, Worked(Moved.AddDays(-1), "09:00", "16:00"))).AssignmentId);
        Assert.Equal(south.Value, After(before, Correct(before, Worked(Moved, "09:00", "16:00"))).AssignmentId);
    }

    [Fact]
    public void AuthorityComesFromTheUnitOfTheDay()
    {
        var nora = Member(RoleCatalogue.Timekeeper, sample.North);
        var (old, recent) = (Worked(Moved.AddDays(-1), "09:00", "17:00"), Worked(Moved, "09:00", "17:00"));
        var entry = TimeEntry.Create(Record(old, nora)!);
        Assert.Throws<AccessDeniedException>(() => Record(recent, nora));
        // Correcting an entry can't carry it into a unit where the actor has no authority.
        Assert.Throws<AccessDeniedException>(() => Correct(entry, recent, nora));
        Assert.Throws<AccessDeniedException>(() => Correct(Recorded(recent), old, nora));
        Assert.Throws<AccessDeniedException>(() => Void(Recorded(recent), nora));

        // A day outside the employment is explained only to someone who can record time in it.
        var early = Worked(Hired.AddDays(-1), "09:00", "17:00");
        Assert.Throws<InvalidCommandException>(() => Record(early, nora));
        var hidden = Assert.Throws<AccessDeniedException>(() => Record(early, nora, employment: second));
        Assert.Equal(hidden.Message, Assert.Throws<AccessDeniedException>(() => Record(early, nora, employment: EmploymentId.New())).Message);

        // Recording and approving are separate permissions, and the register's roles hold neither.
        Assert.Throws<AccessDeniedException>(() => Approve(entry, keeper));
        Assert.Throws<AccessDeniedException>(() => Record(old, approver));
        Assert.Throws<AccessDeniedException>(() => Record(old, Member(RoleCatalogue.WorkforceEditor, sample.Root)));
        Assert.Throws<AccessDeniedException>(() => Timekeeping.Approve(new(sample.Organisation, approver.Membership, WorkerId.New(), entry.Id, 1), As(approver), entry));
    }

    [Fact]
    public void TimeOfOneEmploymentNeverOverlaps()
    {
        var day = new DateOnly(2026, 2, 2);
        var entry = Recorded(Worked(day, "09:00", "17:00"));
        Assert.Throws<InvalidCommandException>(() => Record(Worked(day, "16:59", "18:00"), others: entry));
        Assert.NotNull(Record(Worked(day, "17:00", "18:00"), others: entry));
        Assert.NotNull(Record(Worked(day, "09:00", "17:00"), employment: second, others: entry));
        Assert.NotNull(Record(Worked(day, "09:00", "17:00"), others: After(entry, Void(entry))));
        // An entry doesn't stand in the way of its own correction.
        Assert.Single(Correct(entry, Worked(day, "10:00", "17:00"), others: entry));
        Assert.Throws<InvalidCommandException>(() => Correct(entry, Worked(day, "10:00", "18:00"), others: Recorded(Worked(day, "17:00", "18:00"))));
    }

    [Fact]
    public void ACorrectionNeedsApprovalAgainAndARepeatedRequestChangesNothing()
    {
        var day = new DateOnly(2026, 2, 2);
        var (first, better) = (Worked(day, "09:00", "17:00"), Worked(day, "09:00", "16:00"));
        var recorded = Recorded(first);
        Assert.Null(Record(first, existing: recorded));
        Assert.Throws<InvalidCommandException>(() => Record(better, existing: recorded));

        var approved = After(recorded, Approve(recorded));
        Assert.Equal((TimeStatus.Approved, 2), (approved.Status, approved.Revision));
        Assert.Empty(Approve(approved, revision: 1));

        var corrected = After(approved, Correct(approved, better));
        Assert.Equal((TimeStatus.Recorded, 3, 420), (corrected.Status, corrected.Revision, corrected.Minutes));
        Assert.Empty(Correct(corrected, better, revision: 2));

        // Nobody approves, corrects or voids something that changed after they opened it.
        Assert.Throws<InvalidCommandException>(() => Approve(corrected, revision: 1));
        Assert.Throws<InvalidCommandException>(() => Correct(corrected, first, revision: 1));
        Assert.Throws<InvalidCommandException>(() => Void(corrected, revision: 1));
        var again = After(corrected, Approve(corrected));
        Assert.Throws<InvalidCommandException>(() => Approve(again, revision: 1));

        var voided = After(again, Void(again));
        Assert.Empty(Void(voided, revision: 4));
        Assert.Throws<InvalidCommandException>(() => Approve(voided));
        Assert.Throws<InvalidCommandException>(() => Correct(voided, first));
    }
}
