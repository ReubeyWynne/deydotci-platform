using System.Text.Json.Serialization;
using Deydotci.Platform.Shared;
using JasperFx.Events.Aggregation;

namespace Deydotci.Platform.Attendance;

// Each fact names the entry, and By and At say who made it and when. No fact holds a name or free text, because events
// can't be changed and personal data must be.

/// <summary>Someone recorded time that a worker worked. The assignment is the one that covered the day.</summary>
public record TimeRecorded(TimeEntryId Entry, WorkerId Worker, EmploymentId Employment, AssignmentId Assignment, OrganisationUnitId Unit, WorkedTime Worked, MembershipId By, DateTimeOffset At);

/// <summary>The entry now holds this time instead. It needs approval again.</summary>
public record TimeCorrected(TimeEntryId Entry, AssignmentId Assignment, OrganisationUnitId Unit, WorkedTime Worked, CorrectionReason Reason, MembershipId By, DateTimeOffset At);

/// <summary>Someone approved the entry as it was at the revision, so its time can be paid.</summary>
public record TimeApproved(TimeEntryId Entry, int Revision, MembershipId By, DateTimeOffset At);

/// <summary>The entry doesn't count, and never will again.</summary>
public record TimeVoided(TimeEntryId Entry, VoidReason Reason, MembershipId By, DateTimeOffset At);

/// <summary>A closed list, because free text could carry personal data into an event.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CorrectionReason>))]
public enum CorrectionReason { WrongTimes, WrongBreak, WrongTimeZone, WorkerQuery }

/// <inheritdoc cref="CorrectionReason"/>
[JsonConverter(typeof(JsonStringEnumConverter<VoidReason>))]
public enum VoidReason { RecordedTwice, NotWorked, WrongWorker }

public enum TimeStatus { Recorded, Approved, Voided }

/// <summary>
/// One piece of worked time. Marten builds it from the entry's own stream. The IDs of the worker, employment and
/// assignment stay valid after the worker moves or leaves. <see cref="Revision"/> counts the facts, so a reader who gets
/// one revision twice counts its time once. The plain GUIDs and <see cref="Minutes"/> let the database filter and add up.
/// </summary>
public record TimeEntry(TimeEntryId Id, Guid WorkerId, Guid EmploymentId, Guid AssignmentId, Guid UnitId,
    DateOnly Day, DateTimeOffset Start, DateTimeOffset End, int Minutes, WorkedTime Worked, TimeStatus Status, int Revision) : IdentifiedBy<TimeEntryId>
{
    [JsonIgnore] public WorkerId Worker => new(WorkerId);
    [JsonIgnore] public OrganisationUnitId Unit => new(UnitId);

    public static TimeEntry Create(TimeRecorded e) => new(e.Entry, e.Worker.Value, e.Employment.Value, e.Assignment.Value, e.Unit.Value,
        e.Worked.Day, e.Worked.Start, e.Worked.End, e.Worked.Minutes, e.Worked, TimeStatus.Recorded, 1);

    public TimeEntry Apply(TimeCorrected e) => this with
    {
        AssignmentId = e.Assignment.Value, UnitId = e.Unit.Value, Day = e.Worked.Day, Start = e.Worked.Start, End = e.Worked.End,
        Minutes = e.Worked.Minutes, Worked = e.Worked, Status = TimeStatus.Recorded, Revision = Revision + 1,
    };

    public TimeEntry Apply(TimeApproved e) => this with { Status = TimeStatus.Approved, Revision = Revision + 1 };

    public TimeEntry Apply(TimeVoided e) => this with { Status = TimeStatus.Voided, Revision = Revision + 1 };
}

/// <summary>
/// Makes changes to one worker's time take turns. Every new or corrected entry stores this document at the version that it
/// loaded, so of two overlapping entries that commit at the same time, one fails.
/// </summary>
public record WorkerTime(Guid Id);
