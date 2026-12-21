using System.Text;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Marten;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Workforce;

public static class RegisterWorkerHandler
{
    public static IMartenOp Handle(RegisterWorker command,
        [ReadModel(nameof(RegisterWorker.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(RegisterWorker.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [Entity(nameof(RegisterWorker.Worker), Required = false)] WorkforceRecord? existing,
        TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        new AccessContext(chart, actor).Decide(Permissions.WorkforceWrite, command.Unit, now).ThrowIfDenied();
        var name = command.Name.Trim();
        if (existing is not null)
            return existing.UnitId == command.Unit.Value && existing.Name == name
                ? MartenOps.Nothing()
                : throw new InvalidCommandException("The worker already exists.");
        if (name.Length is 0 or > 120)
            throw new InvalidCommandException("A name must have 1 to 120 characters.");
        return MartenOps.Insert(new WorkforceRecord(command.Worker.Value, command.Unit.Value, name, now));
    }
}

/// <summary>
/// Every read applies the actor's permitted units in the database query, before paging, counting or exporting.
/// </summary>
public static class WorkforceQueries
{
    internal static Guid[] ReadableUnits(OrganisationChart chart, MemberAccess actor, DateTimeOffset now) =>
        [.. AccessPolicy.PermittedUnits(actor, chart, Permissions.WorkforceRead, now).Select(unit => unit.Value)];

    internal static IQueryable<WorkforceRecord> Readable(IQuerySession session, Guid[] units) =>
        session.Query<WorkforceRecord>().Where(record => units.Contains(record.UnitId));

    internal static WorkerRow Row(WorkforceRecord record, OrganisationChart chart) =>
        new(record.Worker, record.Name, record.Unit, chart.Find(record.Unit)?.Name ?? "Unknown unit");
}

public static class ListWorkersHandler
{
    public static async Task<WorkerPage> Handle(ListWorkers query,
        [ReadModel(nameof(ListWorkers.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(ListWorkers.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        IDocumentSession session, TimeProvider clock, CancellationToken cancellation)
    {
        var size = Math.Clamp(query.PageSize, 1, 100);
        var page = Math.Max(1, query.Page);
        var units = WorkforceQueries.ReadableUnits(chart, actor, clock.GetUtcNow());
        if (units.Length == 0) return new([], page, size, 0);

        var readable = WorkforceQueries.Readable(session, units);
        var total = await readable.LongCountAsync(cancellation);
        var records = await readable.OrderBy(r => r.Name).ThenBy(r => r.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(cancellation);
        return new([.. records.Select(r => WorkforceQueries.Row(r, chart))], page, size, total);
    }
}

public static class GetWorkerHandler
{
    /// <summary>Returns nothing for a record outside the actor's scope, so that a direct URL can't confirm that it exists.</summary>
    public static WorkerDetail? Handle(GetWorker query,
        [ReadModel(nameof(GetWorker.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(GetWorker.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [Entity(nameof(GetWorker.Worker), Required = false)] WorkforceRecord? record,
        TimeProvider clock)
    {
        if (record is null) return null;
        var decision = AccessPolicy.Decide(actor, chart, Permissions.WorkforceRead, record.Unit, clock.GetUtcNow());
        return decision.Allowed ? new(WorkforceQueries.Row(record, chart), decision.Explanation) : null;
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
        var records = await WorkforceQueries.Readable(session, units).OrderBy(r => r.Name).ToListAsync(cancellation);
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
