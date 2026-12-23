using System.Text.Json.Serialization;

namespace Deydotci.Platform.Api.Contracts;

/// <summary>Only approved time can be paid.</summary>
[JsonConverter(typeof(NamesOnly<TimeState>))]
public enum TimeState { Recorded, Approved, Voided }

/// <summary>Which of the two to use, when the clocks went back and a time came twice. Every other time came once.</summary>
[JsonConverter(typeof(NamesOnly<RepeatedTime>))]
public enum RepeatedTime { Once, First, Second }

[JsonConverter(typeof(NamesOnly<TimeCorrection>))]
public enum TimeCorrection { WrongTimes, WrongBreak, WrongTimeZone, WorkerQuery }

[JsonConverter(typeof(NamesOnly<TimeVoiding>))]
public enum TimeVoiding { RecordedTwice, NotWorked, WrongWorker }

[JsonConverter(typeof(NamesOnly<TimeChangeKind>))]
public enum TimeChangeKind { Recorded, Corrected, Approved, Voided }

/// <summary>Every reason for a correction or a void. A recording and an approval have none.</summary>
[JsonConverter(typeof(NamesOnly<TimeChangeReason>))]
public enum TimeChangeReason { None, WrongTimes, WrongBreak, WrongTimeZone, WorkerQuery, RecordedTwice, NotWorked, WrongWorker }

/// <summary>
/// Times on the clock of a time zone, which has an IANA name such as Europe/London. An end that is earlier than the start
/// is on the next day. <see cref="Repeated"/> matters only for a time that came twice.
/// </summary>
public sealed record TimesWorked(DateOnly Day, TimeOnly Start, TimeOnly End, string TimeZone, int BreakMinutes, RepeatedTime Repeated);

/// <summary>Records worked time. The client chooses the entry's ID once, so a retry can't record it twice.</summary>
public sealed record RecordTime(string Entry, TimesWorked Times);

/// <summary>Replaces the time of an entry, which then needs approval again. <see cref="Revision"/> is the one that the person saw.</summary>
public sealed record CorrectTime(int Revision, TimesWorked Times, TimeCorrection Reason);

/// <summary>Approves an entry as it was at the revision that the person saw.</summary>
public sealed record ApproveTime(int Revision);

/// <summary>Voids an entry for good.</summary>
public sealed record VoidTime(int Revision, TimeVoiding Reason);

/// <summary>Worked time on the clock of its time zone. <see cref="Minutes"/> leaves out the break and counts a change of the clocks.</summary>
public sealed record WorkedView(DateOnly Day, TimeOnly Start, TimeOnly End, string TimeZone, int BreakMinutes, int Minutes);

/// <summary>One entry. Each change raises <see cref="Revision"/>, so a client that gets one revision twice counts its time once.</summary>
public sealed record TimeEntryView(string Id, int Revision, string WorkerId, string Worker, string EmploymentId, string AssignmentId, string Unit, WorkedView Worked, TimeState Status, bool CanChange, bool CanApprove);

/// <summary>One page of a week that starts on <see cref="Monday"/>. The totals cover every page and leave out voided time.</summary>
public sealed record TimeView(OrganisationContext Context, DateOnly Monday, TimeEntryView[] Rows, Paging Paging, int WaitingMinutes, int ApprovedMinutes);

/// <summary>What someone did to an entry. A recording and a correction show the time that they set.</summary>
public sealed record TimeChangeView(TimeChangeKind Kind, DateTimeOffset At, string Member, WorkedView? Worked, TimeChangeReason Reason);

/// <summary>One entry with every change to it, oldest first.</summary>
public sealed record TimeDetailView(OrganisationContext Context, TimeEntryView Entry, string Employer, TimeChangeView[] Changes);
