using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Workforce;
using Marten;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Attendance;

/// <summary>Records time that a worker worked in one employment.</summary>
public record RecordTime(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, EmploymentId Employment, TimeEntryId Entry, ClockTimes Times);

/// <summary>Replaces the time of an entry. <see cref="Revision"/> is the one that the actor saw.</summary>
public record CorrectTime(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, TimeEntryId Entry, int Revision, ClockTimes Times, CorrectionReason Reason);

/// <summary>Approves an entry as it was at the revision that the actor saw.</summary>
public record ApproveTime(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, TimeEntryId Entry, int Revision);

/// <summary>Voids an entry for good.</summary>
public record VoidTime(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, TimeEntryId Entry, int Revision, VoidReason Reason);

/// <summary>What a decision about time reads: the organisation, the actor and the time.</summary>
public readonly record struct TimeContext(OrganisationChart Chart, MemberAccess Actor, DateTimeOffset Now)
{
    /// <summary>The entry, when the actor holds the permission in its unit. A missing one gets the same refusal as a hidden one.</summary>
    public TimeEntry Require(TimeEntry? entry, WorkerId worker, PermissionKey permission) =>
        entry is not null && entry.Worker == worker && Allows(permission, entry.Unit) ? entry : throw Hidden();

    /// <summary>
    /// The assignment that covered the day. The actor needs authority over its unit, even when the worker has moved or left
    /// since. North can therefore still record last week's time for somebody who works in South today.
    /// </summary>
    public Assignment PlaceOn(DateOnly day, EmploymentHistory? history, EmploymentId id)
    {
        var context = this;
        if (history?.Find(id) is not { } employment) throw Hidden();
        var place = employment.DatedAssignments().Where(dated => dated.Days.Contains(day)).Select(dated => dated.Assignment).FirstOrDefault();
        if (place is not null) return Allows(PermissionKey.AttendanceWrite, place.Unit) ? place : throw Hidden();
        // Only someone who can record time in this employment learns that the day is outside it.
        throw employment.Assignments.Any(assignment => context.Allows(PermissionKey.AttendanceWrite, assignment.Unit))
            ? new InvalidCommandException($"The employment doesn't cover {day:yyyy-MM-dd}.") : Hidden();
    }

    public bool Allows(PermissionKey permission, OrganisationUnitId unit) => AccessPolicy.Decide(Actor, Chart, permission, unit, Now).Allowed;

    private static AccessDeniedException Hidden() => new("You can't do this with this worker's time.");
}

/// <summary>Pure decisions about worked time. Each returns the fact to append, or none for an identical retry.</summary>
public static class Timekeeping
{
    /// <param name="others">The entries of the same employment that overlap the new time.</param>
    public static TimeRecorded? Record(RecordTime command, WorkedTime worked, TimeContext context, EmploymentHistory? history, TimeEntry? existing, IReadOnlyCollection<TimeEntry> others)
    {
        var place = context.PlaceOn(worked.Day, history, command.Employment);
        if (existing is not null)
            return existing.Worker == command.Worker && existing.EmploymentId == command.Employment.Value && existing.Worked == worked ? null
                : throw new InvalidCommandException("The entry already exists.");
        RejectOverlap(command.Entry, command.Employment.Value, worked, others);
        return new(command.Entry, command.Worker, command.Employment, place.Id, place.Unit, worked, context.Actor.Membership, context.Now);
    }

    /// <summary>The actor needs authority over the unit of the entry, and over the unit of the corrected day.</summary>
    public static object[] Correct(CorrectTime command, WorkedTime worked, TimeContext context, EmploymentHistory? history, TimeEntry? entry, IReadOnlyCollection<TimeEntry> others)
    {
        var current = context.Require(entry, command.Worker, PermissionKey.AttendanceWrite);
        RejectVoided(current);
        var place = context.PlaceOn(worked.Day, history, new(current.EmploymentId));
        if (current.Worked == worked) return [];
        if (!Enum.IsDefined(command.Reason))
            throw new InvalidCommandException("Choose a reason from the list.");
        RejectStale(current, command.Revision);
        RejectOverlap(current.Id, current.EmploymentId, worked, others);
        return [new TimeCorrected(current.Id, place.Id, place.Unit, worked, command.Reason, context.Actor.Membership, context.Now)];
    }

    public static object[] Approve(ApproveTime command, TimeContext context, TimeEntry? entry)
    {
        var current = context.Require(entry, command.Worker, PermissionKey.AttendanceApprove);
        RejectVoided(current);
        // The approval itself is one revision, so a repeated request names the one before it.
        if (current.Status == TimeStatus.Approved && command.Revision == current.Revision - 1) return [];
        RejectStale(current, command.Revision);
        return current.Status == TimeStatus.Approved ? [] : [new TimeApproved(current.Id, current.Revision, context.Actor.Membership, context.Now)];
    }

    public static object[] Void(VoidTime command, TimeContext context, TimeEntry? entry)
    {
        var current = context.Require(entry, command.Worker, PermissionKey.AttendanceWrite);
        if (current.Status == TimeStatus.Voided) return [];
        if (!Enum.IsDefined(command.Reason))
            throw new InvalidCommandException("Choose a reason from the list.");
        RejectStale(current, command.Revision);
        return [new TimeVoided(current.Id, command.Reason, context.Actor.Membership, context.Now)];
    }

    private static void RejectVoided(TimeEntry entry)
    {
        if (entry.Status == TimeStatus.Voided) throw new InvalidCommandException("This time was voided. Record it again if it was worked.");
    }

    private static void RejectStale(TimeEntry entry, int revision)
    {
        if (entry.Revision != revision) throw new InvalidCommandException("Someone changed this time after you opened it. Reload the page and check it again.");
    }

    /// <summary>Two employments can overlap, because each employer keeps its own time.</summary>
    private static void RejectOverlap(TimeEntryId id, Guid employment, WorkedTime worked, IEnumerable<TimeEntry> others)
    {
        if (others.Any(other => other.Id != id && other.EmploymentId == employment && other.Status != TimeStatus.Voided && other.Worked.Overlaps(worked.Start, worked.End)))
            throw new InvalidCommandException("The worker already has time in this employment that overlaps.");
    }
}

// The next two handlers load WorkerTime before they look for overlapping entries, and store it with the entry. An entry that
// commits after the look therefore changes the document first, and this write fails.

public static class RecordTimeHandler
{
    [Emits(typeof(TimeRecorded))]
    public static async Task<IEnumerable<IMartenOp>> Handle(RecordTime command,
        [ReadModel(nameof(RecordTime.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(RecordTime.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [ReadModel(nameof(RecordTime.Worker), Required = false)] EmploymentHistory? history,
        [ReadModel(nameof(RecordTime.Entry), Required = false)] TimeEntry? existing,
        [Entity(nameof(RecordTime.Worker), Required = false)] WorkerTime? turn,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow();
        var worked = WorkedTime.From(command.Times, now);
        var others = await session.OverlappingAsync(command.Employment.Value, worked, cancellation);
        return Timekeeping.Record(command, worked, new(chart, actor, now), history, existing, others) is { } recorded
            ? [MartenOps.StartStream<TimeEntry>(command.Entry.Value, recorded), TakeTurn(command.Worker, turn)] : [];
    }

    internal static IMartenOp TakeTurn(WorkerId worker, WorkerTime? turn) =>
        turn is null ? MartenOps.Insert(new WorkerTime(worker.Value)) : MartenOps.Store(turn);
}

public static class CorrectTimeHandler
{
    [Emits(typeof(TimeCorrected))]
    public static async Task<(Events, IMartenOp)> Handle(CorrectTime command,
        [ReadModel(nameof(CorrectTime.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(CorrectTime.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [ReadModel(nameof(CorrectTime.Worker), Required = false)] EmploymentHistory? history,
        [WriteModel(nameof(CorrectTime.Entry), Required = false)] TimeEntry? entry,
        [Entity(nameof(CorrectTime.Worker), Required = false)] WorkerTime? turn,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation)
    {
        var now = clock.GetUtcNow();
        var worked = WorkedTime.From(command.Times, now);
        var others = entry is null ? [] : await session.OverlappingAsync(entry.EmploymentId, worked, cancellation);
        var facts = Timekeeping.Correct(command, worked, new(chart, actor, now), history, entry, others);
        return facts.Length == 0 ? ([], MartenOps.Nothing()) : ([.. facts], RecordTimeHandler.TakeTurn(command.Worker, turn));
    }
}

public static class ApproveTimeHandler
{
    [Emits(typeof(TimeApproved))]
    public static Events Handle(ApproveTime command,
        [ReadModel(nameof(ApproveTime.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(ApproveTime.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [WriteModel(nameof(ApproveTime.Entry), Required = false)] TimeEntry? entry,
        TimeProvider clock) =>
        [.. Timekeeping.Approve(command, new(chart, actor, clock.GetUtcNow()), entry)];
}

public static class VoidTimeHandler
{
    [Emits(typeof(TimeVoided))]
    public static Events Handle(VoidTime command,
        [ReadModel(nameof(VoidTime.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(VoidTime.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [WriteModel(nameof(VoidTime.Entry), Required = false)] TimeEntry? entry,
        TimeProvider clock) =>
        [.. Timekeeping.Void(command, new(chart, actor, clock.GetUtcNow()), entry)];
}
