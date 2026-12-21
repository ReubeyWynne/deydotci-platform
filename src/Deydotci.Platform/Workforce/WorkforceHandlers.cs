using System.Text;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Marten;
using Wolverine.Marten;

namespace Deydotci.Platform.Workforce;

public static class RegisterWorkerHandler
{
    public static async Task<(AccessContext, WorkforceRecord?)> LoadAsync(RegisterWorker command, IDocumentSession session, CancellationToken cancellation) =>
        (await AccessContext.LoadAsync(session, command.Actor, cancellation),
         await session.LoadAsync<WorkforceRecord>(command.Worker.Value, cancellation));

    public static IMartenOp Handle(RegisterWorker command, AccessContext context, WorkforceRecord? existing, TimeProvider clock)
    {
        var now = clock.GetUtcNow();
        context.Decide(Permissions.WorkforceWrite, command.Unit, now).ThrowIfDenied();
        if (existing is not null)
            return existing.UnitId == command.Unit.Value && existing.Name == command.Name.Trim()
                ? MartenOps.Nothing()
                : throw new InvalidCommandException("The worker already exists.");
        var name = command.Name.Trim();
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
    internal static Guid[] ReadableUnits(AccessContext context, DateTimeOffset now) =>
        [.. AccessPolicy.PermittedUnits(context.Actor, context.Chart, Permissions.WorkforceRead, now).Select(unit => unit.Value)];

    internal static IQueryable<WorkforceRecord> Readable(IQuerySession session, Guid[] units) =>
        session.Query<WorkforceRecord>().Where(record => units.Contains(record.UnitId));

    internal static WorkerRow Row(WorkforceRecord record, OrganisationChart chart) =>
        new(record.Worker, record.Name, record.Unit, chart.Find(record.Unit)?.Name ?? "Unknown unit");
}

public static class ListWorkersHandler
{
    public static Task<AccessContext> LoadAsync(ListWorkers query, IDocumentSession session, CancellationToken cancellation) =>
        AccessContext.LoadAsync(session, query.Actor, cancellation);

    public static async Task<WorkerPage> Handle(ListWorkers query, AccessContext context, IDocumentSession session, TimeProvider clock, CancellationToken cancellation)
    {
        var size = Math.Clamp(query.PageSize, 1, 100);
        var page = Math.Max(1, query.Page);
        var units = WorkforceQueries.ReadableUnits(context, clock.GetUtcNow());
        if (units.Length == 0) return new([], page, size, 0);

        var readable = WorkforceQueries.Readable(session, units);
        var total = await readable.LongCountAsync(cancellation);
        var records = await readable.OrderBy(r => r.Name).ThenBy(r => r.Id)
            .Skip((page - 1) * size).Take(size).ToListAsync(cancellation);
        return new([.. records.Select(r => WorkforceQueries.Row(r, context.Chart))], page, size, total);
    }
}

public static class GetWorkerHandler
{
    public static Task<AccessContext> LoadAsync(GetWorker query, IDocumentSession session, CancellationToken cancellation) =>
        AccessContext.LoadAsync(session, query.Actor, cancellation);

    /// <summary>Returns nothing for a record outside the actor's scope, so that a direct URL can't confirm that it exists.</summary>
    public static async Task<WorkerDetail?> Handle(GetWorker query, AccessContext context, IDocumentSession session, TimeProvider clock, CancellationToken cancellation)
    {
        var record = await session.LoadAsync<WorkforceRecord>(query.Worker.Value, cancellation);
        if (record is null) return null;
        var decision = context.Decide(Permissions.WorkforceRead, record.Unit, clock.GetUtcNow());
        return decision.Allowed ? new(WorkforceQueries.Row(record, context.Chart), decision.Explanation) : null;
    }
}

public static class ExportWorkersHandler
{
    public static Task<AccessContext> LoadAsync(ExportWorkers query, IDocumentSession session, CancellationToken cancellation) =>
        AccessContext.LoadAsync(session, query.Actor, cancellation);

    public static async Task<string> Handle(ExportWorkers query, AccessContext context, IDocumentSession session, TimeProvider clock, CancellationToken cancellation)
    {
        var units = WorkforceQueries.ReadableUnits(context, clock.GetUtcNow());
        var csv = new StringBuilder("worker_id,name,unit\n");
        if (units.Length == 0) return csv.ToString();
        var records = await WorkforceQueries.Readable(session, units).OrderBy(r => r.Name).ToListAsync(cancellation);
        foreach (var record in records)
            csv.Append(record.Id.ToString("N")).Append(',').Append(Csv(record.Name)).Append(',')
               .Append(Csv(context.Chart.Find(record.Unit)?.Name ?? "")).Append('\n');
        return csv.ToString();
    }

    /// <summary>Quotes a field, and neutralises a leading formula character so that a spreadsheet can't run it.</summary>
    internal static string Csv(string value)
    {
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
