using System.Text;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Marten;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Workforce;

/// <summary>Pure decisions about workforce records.</summary>
public static class Registration
{
    /// <summary>
    /// Decides a registration. It returns the record to insert, or nothing for an identical retry of a registration
    /// that already committed. Any other command for an existing worker is rejected.
    /// </summary>
    public static WorkforceRecord? Decide(RegisterWorker command, OrganisationChart chart, MemberAccess actor, WorkforceRecord? existing, DateTimeOffset now)
    {
        AccessPolicy.Decide(actor, chart, PermissionKey.WorkforceWrite, command.Unit, now).ThrowIfDenied();
        var name = command.Name.Trim();
        if (existing is not null)
            return existing.UnitId == command.Unit.Value && existing.Name == name
                ? null
                : throw new InvalidCommandException("The worker already exists.");
        if (name.Length is 0 or > 120)
            throw new InvalidCommandException("A name must have 1 to 120 characters.");
        return new WorkforceRecord(command.Worker.Value, command.Unit.Value, name, now);
    }
}

public static class RegisterWorkerHandler
{
    public static IMartenOp Handle(RegisterWorker command,
        [ReadModel(nameof(RegisterWorker.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(RegisterWorker.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [Entity(nameof(RegisterWorker.Worker), Required = false)] WorkforceRecord? existing,
        TimeProvider clock) =>
        Registration.Decide(command, chart, actor, existing, clock.GetUtcNow()) is { } record
            ? MartenOps.Insert(record)
            : MartenOps.Nothing();
}

/// <summary>
/// Every read applies the actor's permitted units in the database query, before paging, counting or exporting.
/// </summary>
public static class WorkforceQueries
{
    internal static Guid[] ReadableUnits(OrganisationChart chart, MemberAccess actor, DateTimeOffset now) =>
        [.. AccessPolicy.PermittedUnits(actor, chart, PermissionKey.WorkforceRead, now).Select(unit => unit.Value)];

    internal static IQueryable<WorkforceRecord> Readable(IQuerySession session, Guid[] units) =>
        session.Query<WorkforceRecord>().Where(record => units.Contains(record.UnitId))
            .OrderBy(record => record.Name).ThenBy(record => record.Id);

    internal static WorkerRow Row(WorkforceRecord record, OrganisationChart chart) =>
        new(record.Worker, record.Name, record.Unit, chart.Find(record.Unit)?.Name ?? "Unknown unit");
}

/// <summary>
/// One page of the workforce records that the actor can read, ordered by name and then ID. The list query and the
/// organisation page both fetch it, so their rows and totals always agree.
/// </summary>
public sealed record ReadWorkerPage(OrganisationChart Chart, MemberAccess Actor, DateTimeOffset Now, int Page = 1, int PageSize = 25)
    : IQueryPlan<WorkerPage>
{
    public async Task<WorkerPage> Fetch(IQuerySession session, CancellationToken token)
    {
        var size = Math.Clamp(PageSize, 1, 100);
        var page = Math.Max(1, Page);
        var units = WorkforceQueries.ReadableUnits(Chart, Actor, Now);
        if (units.Length == 0) return new([], page, size, 0);

        var readable = WorkforceQueries.Readable(session, units);
        var total = await readable.LongCountAsync(token);
        var records = await readable.Skip((page - 1) * size).Take(size).ToListAsync(token);
        return new([.. records.Select(r => WorkforceQueries.Row(r, Chart))], page, size, total);
    }
}

public static class ListWorkersHandler
{
    public static Task<WorkerPage> Handle(ListWorkers query,
        [ReadModel(nameof(ListWorkers.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(ListWorkers.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation) =>
        session.QueryByPlanAsync(new ReadWorkerPage(chart, actor, clock.GetUtcNow(), query.Page, query.PageSize), cancellation);
}

public static class GetWorkerHandler
{
    /// <summary>Returns nothing for a record outside the actor's scope, so that a direct URL can't confirm that it exists.</summary>
    public static WorkerDetail? Handle(GetWorker query,
        [ReadModel(nameof(GetWorker.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(GetWorker.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [Entity(nameof(GetWorker.Worker), Required = false)] WorkforceRecord? record,
        [Entity(nameof(GetWorker.Worker), Required = false)] ConfidentialDetails? details,
        TimeProvider clock)
    {
        if (record is null) return null;
        var now = clock.GetUtcNow();
        var decision = AccessPolicy.Decide(actor, chart, PermissionKey.WorkforceRead, record.Unit, now);
        if (!decision.Allowed) return null;
        bool Can(PermissionKey permission) => AccessPolicy.Decide(actor, chart, permission, record.Unit, now).Allowed;
        return new(WorkforceQueries.Row(record, chart), decision.Explanation, details is null ? [] : [.. details.Values.Keys.Order()],
            Can(PermissionKey.WorkforceWrite), Can(PermissionKey.WorkforceDisclose),
            chart.SignIn.FindStepUp(query.Session, now) is null ? chart.SignIn.StepUpRequirement() : null);
    }
}

public static class ExportWorkersHandler
{
    public static async Task<string> Handle(ExportWorkers query,
        [ReadModel(nameof(ExportWorkers.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(ExportWorkers.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        IDocumentSession session, TimeProvider clock, CancellationToken cancellation)
    {
        var units = WorkforceQueries.ReadableUnits(chart, actor, clock.GetUtcNow());
        var csv = new StringBuilder("worker_id,name,unit\n");
        if (units.Length == 0) return csv.ToString();
        var records = await WorkforceQueries.Readable(session, units).ToListAsync(cancellation);
        foreach (var record in records)
            csv.Append(record.Id.ToString("N")).Append(',').Append(Csv(record.Name)).Append(',')
               .Append(Csv(chart.Find(record.Unit)?.Name ?? "")).Append('\n');
        return csv.ToString();
    }

    /// <summary>Quotes a field, and neutralises a leading formula character so that a spreadsheet can't run it.</summary>
    internal static string Csv(string value)
    {
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
