using System.Text.Json.Serialization;

namespace Deydotci.Platform.Api.Contracts;

[JsonConverter(typeof(NamesOnly<DetailKind>))]
public enum DetailKind { HomeAddress, BankAccount, NationalId }

/// <summary>Why a member reveals a detail. The list is closed, because free text could carry the value into the audit.</summary>
[JsonConverter(typeof(NamesOnly<DisclosureReason>))]
public enum DisclosureReason { Payroll, IdentityCheck, EmergencyContact, WorkerRequest }

[JsonConverter(typeof(NamesOnly<DisclosureResult>))]
public enum DisclosureResult { Disclosed, AccessDenied, StepUpRequired, NothingRecorded, WorkerNotFound }

public sealed record WorkerView(string Id, string Name, string UnitName);

/// <summary>One page of the workers that the viewer can read. <see cref="WritableUnits"/> are where they can register one.</summary>
public sealed record WorkersView(OrganisationContext Context, WorkerView[] Rows, Paging Paging, UnitView[] WritableUnits);

/// <summary>The client chooses the worker's ID once, so a retry can't register the worker twice.</summary>
public sealed record RegisterWorker(string Worker, string Unit, string Name);

/// <summary>
/// One worker with every confidential value hidden. <see cref="Held"/> names the kinds that are recorded.
/// <see cref="StepUp"/> is what the session needs before it can reveal one.
/// </summary>
public sealed record WorkerDetailView(OrganisationContext Context, WorkerView Worker, string Access, DetailKind[] Held, bool CanRecord,
    bool CanDisclose, SignInNeeded? StepUp);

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
