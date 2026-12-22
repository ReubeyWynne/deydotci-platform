using System.Text.Json.Serialization;

namespace Deydotci.Platform.Api.Contracts;

[JsonConverter(typeof(NamesOnly<DetailKind>))]
public enum DetailKind { HomeAddress, BankAccount, NationalId }

/// <summary>Why a member reveals a detail. The list is closed, because free text could carry the value into the audit.</summary>
[JsonConverter(typeof(NamesOnly<DisclosureReason>))]
public enum DisclosureReason { Payroll, IdentityCheck, EmergencyContact, WorkerRequest }

[JsonConverter(typeof(NamesOnly<DisclosureResult>))]
public enum DisclosureResult { Disclosed, AccessDenied, StepUpRequired, NothingRecorded, WorkerNotFound }

[JsonConverter(typeof(NamesOnly<WorkStatus>))]
public enum WorkStatus { Upcoming, Current, Ended }

/// <summary>
/// One worker as the viewer's scope shows them. The units and employers are the current ones, or else the planned ones, or
/// else the last.
/// </summary>
public sealed record WorkerView(string Id, string Name, string[] Units, string[] Employers, WorkStatus Status);

/// <summary>One page of the workers that the viewer can read. <see cref="WritableUnits"/> are where they can register one.</summary>
public sealed record WorkersView(OrganisationContext Context, WorkerView[] Rows, Paging Paging, UnitView[] WritableUnits, EmployerView[] Employers);

/// <summary>
/// Registers a person with their first employment, from <see cref="FirstDay"/>. The client chooses the worker's ID once,
/// so a retry can't register the worker twice.
/// </summary>
public sealed record RegisterWorker(string Worker, string Name, string Employer, string Unit, DateOnly FirstDay);

/// <summary>Starts another employment. The client chooses its ID once, so a retry can't start it twice.</summary>
public sealed record StartEmployment(string Employment, string Employer, string Unit, DateOnly FirstDay);

/// <summary>Assigns the worker to another unit from <see cref="FirstDay"/>. The client chooses the assignment's ID once.</summary>
public sealed record MoveWorker(string Assignment, string Unit, DateOnly FirstDay);

/// <summary>Ends an employment after <see cref="LastDay"/>, or corrects the last day of one that ended.</summary>
public sealed record EndEmployment(DateOnly LastDay);

/// <summary>The kind of a contract. A casual one can guarantee no hours.</summary>
[JsonConverter(typeof(NamesOnly<ContractType>))]
public enum ContractType { Permanent, FixedTerm, Casual }

/// <summary>
/// Agrees the terms of an employment from <see cref="FirstDay"/>. A fixed term needs <see cref="LastDay"/>, and no other
/// kind has one. The client chooses the contract's ID once, so a retry can't agree it twice.
/// </summary>
public sealed record AgreeContract(string Contract, ContractType Type, decimal WeeklyHours, DateOnly FirstDay, DateOnly? LastDay);

/// <summary>Sets the number by which the employer knows the worker. No other worker of the employer can have it.</summary>
public sealed record SetEmployeeNumber(string Number);

/// <summary>The terms of an employment on the days that they apply.</summary>
public sealed record ContractView(ContractType Type, decimal WeeklyHours, DateOnly FirstDay, DateOnly? LastDay, WorkStatus Status);

/// <summary>A stay in one unit. Both days are included, and no last day means that no end is known.</summary>
public sealed record AssignmentView(string UnitName, DateOnly FirstDay, DateOnly? LastDay);

/// <summary>One employment, with the assignments that the viewer can read. <see cref="CanChange"/> allows a move, an end, a contract and an employee number. <see cref="CanRecordTime"/> allows worked time.</summary>
public sealed record EmploymentView(string Id, string EmployerId, string Employer, string? EmployeeNumber, DateOnly FirstDay, DateOnly? LastDay, WorkStatus Status, AssignmentView[] Assignments, ContractView[] Contracts, bool CanChange, bool CanRecordTime);

/// <summary>
/// One worker with every confidential value hidden. <see cref="Held"/> names the kinds that are recorded.
/// <see cref="StepUp"/> is what the session needs before it can reveal one. <see cref="WritableUnits"/> are where the
/// viewer can place a worker, and <see cref="Employers"/> are the choices for another employment.
/// </summary>
public sealed record WorkerDetailView(OrganisationContext Context, WorkerView Worker, string Access, EmploymentView[] Employments, UnitView[] WritableUnits,
    EmployerView[] Employers, DetailKind[] Held, bool CanWrite, bool CanDisclose, SignInNeeded? StepUp);

public sealed record RecordDetail(string Value)
{
    /// <summary>Leaves the value out, so that no log line that prints this record can hold it.</summary>
    public override string ToString() => nameof(RecordDetail);
}

public sealed record DiscloseDetail(DetailKind Kind, DisclosureReason Purpose);

/// <summary>One revealed value. Nothing may store or cache it.</summary>
public sealed record DisclosedDetail(OrganisationContext Context, string Value)
{
    /// <inheritdoc cref="RecordDetail.ToString"/>
    public override string ToString() => nameof(DisclosedDetail);
}

public sealed record DisclosureView(DateTimeOffset At, string Member, string Worker, DetailKind Kind, DisclosureReason Purpose, DisclosureResult Result);

public sealed record DisclosuresView(OrganisationContext Context, DisclosureView[] Rows, Paging Paging);
