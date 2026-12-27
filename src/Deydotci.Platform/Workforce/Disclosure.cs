using System.Text.Json.Serialization;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Protection;
using Deydotci.Platform.Shared;
using Marten;
using Marten.Linq.MatchesSql;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Workforce;

/// <summary>
/// Why a member reveals a detail. It is a closed list, because free text could carry the confidential value into the audit.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<DisclosurePurpose>))]
public enum DisclosurePurpose { Payroll, IdentityCheck, EmergencyContact, WorkerRequest }

[JsonConverter(typeof(JsonStringEnumConverter<DisclosureOutcome>))]
public enum DisclosureOutcome { Disclosed, AccessDenied, StepUpRequired, NothingRecorded, WorkerNotFound }

/// <summary>
/// Reveals one confidential detail. It is a command, because every attempt writes to the audit. The caller passes the
/// session's sign-ins, so a message from inside the host needs the same recent sign-in as a request.
/// </summary>
public record DiscloseWorkerDetail(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, DisclosureId Disclosure,
    DetailCategory Category, DisclosurePurpose Purpose, SessionAuthentication[] Session);

/// <summary>The answer to one attempt. Only <see cref="DisclosureOutcome.Disclosed"/> carries a value.</summary>
public record Disclosure(DisclosureOutcome Outcome, string Explanation, Sensitive? Value = null, SignInRequirement? StepUp = null);

/// <summary>
/// The audit of one attempt: who tried, why, for which kind of detail, and what happened. It never holds the value. It
/// keeps the grant and the sign-in that allowed a disclosure, because neither can be worked out later. It also keeps the
/// worker's units at that time, so the auditors of each one see it after the worker has moved.
/// </summary>
public record DisclosureRecord(Guid Id, Guid WorkerId, Guid[] UnitIds, Guid ActorId, DetailCategory Category, DisclosurePurpose Purpose,
    DisclosureOutcome Outcome, DateTimeOffset At, Guid? GrantId, SessionAuthentication? SignIn);

/// <summary>Pure decisions about revealing confidential details.</summary>
public static class Disclosures
{
    /// <summary>
    /// The actor needs to read the worker, <see cref="PermissionKey.WorkforceDisclose"/> on one of the worker's units, and a
    /// recent sign-in that the organisation accepts. Every attempt on an existing worker returns a record to store, and
    /// a refusal is an answer rather than an exception, because an exception would roll the record back. An allowed
    /// attempt also returns the encrypted value to open, so nothing is decrypted before the decision.
    /// </summary>
    public static (Disclosure Answer, DisclosureRecord? Audit, SealedValue? ToOpen) Decide(DiscloseWorkerDetail command, OrganisationChart chart, MemberAccess actor,
        WorkerRecord? worker, ConfidentialDetails? details, DateTimeOffset now)
    {
        if (!Enum.IsDefined(command.Category) || !Enum.IsDefined(command.Purpose))
            throw new InvalidCommandException("Choose a kind of detail and a purpose from the lists.");
        var hidden = new Disclosure(DisclosureOutcome.WorkerNotFound, "The worker doesn't exist, or you can't see them.");
        if (worker is null) return (hidden, null, null);

        var access = worker.Decide(actor, chart, PermissionKey.WorkforceDisclose, now);
        var signIn = chart.SignIn.FindStepUp(command.Session, now);
        DisclosureRecord Audit(DisclosureOutcome outcome) => new(command.Disclosure.Value, worker.Id,
            [.. worker.PlacesOn(now.ToDay()).Select(place => place.UnitId).Distinct()], actor.Membership.Value,
            command.Category, command.Purpose, outcome, now, access.Grant?.Value, signIn);

        // The audit names the refusal, and the answer doesn't confirm that a worker outside the actor's scope exists.
        if (!worker.Decide(actor, chart, PermissionKey.WorkforceRead, now).Allowed)
            return (hidden, Audit(DisclosureOutcome.AccessDenied), null);
        if (!access.Allowed)
            return (new(DisclosureOutcome.AccessDenied, access.Explanation), Audit(DisclosureOutcome.AccessDenied), null);
        if (signIn is null)
            return (new(DisclosureOutcome.StepUpRequired, "This needs a recent sign-in.", StepUp: chart.SignIn.StepUpRequirement()), Audit(DisclosureOutcome.StepUpRequired), null);
        return details?.Values.GetValueOrDefault(command.Category) is { } value
            ? (new(DisclosureOutcome.Disclosed, access.Explanation), Audit(DisclosureOutcome.Disclosed), value)
            : (new(DisclosureOutcome.NothingRecorded, "Nothing is recorded."), Audit(DisclosureOutcome.NothingRecorded), null);
    }
}

public static class DiscloseWorkerDetailHandler
{
    /// <summary>Wolverine commits the audit record before it returns the answer, so no value leaves without its record.</summary>
    public static async Task<(Disclosure, IMartenOp)> Handle(DiscloseWorkerDetail command,
        [ReadModel(nameof(DiscloseWorkerDetail.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(DiscloseWorkerDetail.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [Entity(nameof(DiscloseWorkerDetail.Worker), Required = false)] WorkerRecord? worker,
        [Entity(nameof(DiscloseWorkerDetail.Worker), Required = false)] ConfidentialDetails? details,
        ValueProtector protector, TimeProvider clock, CancellationToken cancellation)
    {
        var (answer, audit, toOpen) = Disclosures.Decide(command, chart, actor, worker, details, clock.GetUtcNow());
        if (toOpen is not null)
            answer = answer with { Value = await protector.OpenAsync(toOpen, ConfidentialDetails.ContextOf(chart.Organisation, command.Worker, command.Category), cancellation) };
        return (answer, audit is null ? MartenOps.Nothing() : MartenOps.Insert(audit));
    }
}

/// <summary>
/// One page of the audit, newest first, for the units in which the actor holds <see cref="PermissionKey.WorkforceAudit"/>.
/// <paramref name="Search"/> finds the name of a member or a worker.
/// </summary>
public record ListDisclosures(RootOrganisationId Organisation, MembershipId Actor, int Page = 1, int PageSize = 25,
    string? Search = null, DetailCategory? Category = null, DisclosureOutcome? Outcome = null);

public record DisclosureRow(DateTimeOffset At, string Actor, string Worker, DetailCategory Category, DisclosurePurpose Purpose, DisclosureOutcome Outcome);

public record DisclosurePage(DisclosureRow[] Rows, int Page, int PageSize, long Total)
{
    public int PageCount => (int)Math.Max(1, (Total + PageSize - 1) / PageSize);
}

public static class ListDisclosuresHandler
{
    public static async Task<DisclosurePage> Handle(ListDisclosures query,
        [ReadModel(nameof(ListDisclosures.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(ListDisclosures.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation)
    {
        var size = Math.Clamp(query.PageSize, 1, 100);
        var page = Math.Max(1, query.Page);
        Guid[] units = [.. AccessPolicy.PermittedUnits(actor, chart, PermissionKey.WorkforceAudit, clock.GetUtcNow()).Select(unit => unit.Value)];
        if (units.Length == 0) return new([], page, size, 0);

        var readable = session.Query<DisclosureRecord>().Where(record => record.UnitIds.Any(unit => units.Contains(unit)));
        // The records hold these by name, and Marten would compare them as numbers.
        if (query.Category is { } category) readable = readable.Where(record => record.MatchesSql("d.data ->> 'Category' = ?", category.ToString()));
        if (query.Outcome is { } outcome) readable = readable.Where(record => record.MatchesSql("d.data ->> 'Outcome' = ?", outcome.ToString()));
        if (query.Search?.Trim() is { Length: > 0 } term)
        {
            // The records hold IDs only, so the names are found first.
            Guid[] foundWorkers = [.. await session.Query<WorkerRecord>().Where(worker => worker.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                .Select(worker => worker.Id).ToListAsync(cancellation)];
            Guid[] foundMembers = [.. (await session.Query<MemberAccess>().Where(member => member.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase))
                .ToListAsync(cancellation)).Select(member => member.Id.Value)];
            readable = readable.Where(record => foundWorkers.Contains(record.WorkerId) || foundMembers.Contains(record.ActorId));
        }
        var total = await readable.LongCountAsync(cancellation);
        var records = await readable.OrderByDescending(record => record.At).ThenBy(record => record.Id).Skip((page - 1) * size).Take(size).ToListAsync(cancellation);
        // The names come from the documents that own them.
        var workers = (await session.LoadManyAsync<WorkerRecord>(cancellation, records.Select(r => r.WorkerId).Distinct()))
            .ToDictionary(worker => worker.Id, worker => worker.Name);
        MembershipId[] actors = [.. records.Select(r => new MembershipId(r.ActorId)).Distinct()];
        var names = (await session.Query<MemberAccess>().Where(member => member.Id.IsOneOf(actors)).ToListAsync(cancellation))
            .ToDictionary(member => member.Id.Value, member => member.DisplayName);
        return new([.. records.Select(r => new DisclosureRow(r.At, names.GetValueOrDefault(r.ActorId, "Unknown member"),
            workers.GetValueOrDefault(r.WorkerId, "Unknown worker"), r.Category, r.Purpose, r.Outcome))], page, size, total);
    }
}
