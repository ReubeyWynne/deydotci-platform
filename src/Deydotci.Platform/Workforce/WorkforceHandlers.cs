using System.Text;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Marten;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Workforce;

/// <summary>
/// Every read applies the actor's permitted units in the database query, before paging, counting or exporting.
/// </summary>
public static class WorkforceQueries
{
    public static Guid[] ReadableUnits(OrganisationChart chart, MemberAccess actor, DateTimeOffset now) =>
        [.. AccessPolicy.PermittedUnits(actor, chart, PermissionKey.WorkforceRead, now).Select(unit => unit.Value)];

    /// <summary>The same rule as <see cref="WorkerRecord.PlacesOn"/>, in PostgreSQL.</summary>
    internal static IQueryable<WorkerRecord> Readable(IQuerySession session, Guid[] units, DateOnly today) =>
        session.Query<WorkerRecord>().Where(record => record.Places.Any(place => units.Contains(place.UnitId) && place.VisibleUntil >= today))
            .OrderBy(record => record.Name).ThenBy(record => record.Id);

    public static WorkerRow Row(WorkerRecord record, OrganisationChart chart, Guid[] units, DateOnly today)
    {
        var places = record.PlacesOn(today).Where(place => units.Contains(place.UnitId)).ToLookup(place => new DayPeriod(place.FirstDay, place.LastDay).StatusOn(today));
        var status = new[] { EmploymentStatus.Current, EmploymentStatus.Upcoming, EmploymentStatus.Ended }.First(places.Contains);
        return new(record.Worker, record.Name,
            [.. places[status].Select(place => UnitName(chart, new(place.UnitId))).Distinct().Order()],
            [.. places[status].Select(place => EmployerName(chart, new(place.EmployerId))).Distinct().Order()], status);
    }

    internal static string UnitName(OrganisationChart chart, OrganisationUnitId unit) => chart.Find(unit)?.Name ?? "Unknown unit";

    internal static string EmployerName(OrganisationChart chart, EmployerId employer) => chart.FindEmployer(employer)?.Name ?? "Unknown employer";

    /// <summary>
    /// The employments with an assignment in one of the units, newest first, and only those assignments. A reader in North
    /// therefore never learns about a second job in South.
    /// </summary>
    public static IEnumerable<EmploymentEntry> Entries(EmploymentHistory history, IReadOnlyList<Employee> employees, OrganisationChart chart, MemberAccess actor, Guid[] units, bool canWrite, DateTimeOffset now) =>
        from employment in history.Employments
        let assignments = employment.DatedAssignments().Where(dated => units.Contains(dated.Assignment.Unit.Value)).ToArray()
        where assignments.Length > 0
        orderby employment.Days.FirstDay descending
        select new EmploymentEntry(employment.Id, employment.Employer, EmployerName(chart, employment.Employer),
            employees.FirstOrDefault(employee => employee.EmployerId == employment.Employer.Value)?.Number, [.. employment.DatedContracts()],
            employment.Days, employment.Days.StatusOn(now.ToDay()),
            [.. assignments.Select(dated => new AssignmentEntry(dated.Assignment.Unit, UnitName(chart, dated.Assignment.Unit), dated.Days))],
            canWrite && WorkerRecord.AnyOf(employment.UnitsOn(now.ToDay()), actor, chart, PermissionKey.WorkforceWrite, now).Allowed);
}

/// <summary>
/// One page of the workforce records that the actor can read, ordered by name and then ID. The list query and the
/// organisation page both fetch it, so their rows and totals always agree.
/// </summary>
public sealed record ReadWorkerPage(OrganisationChart Chart, MemberAccess Actor, DateTimeOffset Now, int Page = 1, int PageSize = 25, string? Search = null)
    : IQueryPlan<WorkerPage>
{
    public async Task<WorkerPage> Fetch(IQuerySession session, CancellationToken token)
    {
        var size = Math.Clamp(PageSize, 1, 100);
        var page = Math.Max(1, Page);
        var units = WorkforceQueries.ReadableUnits(Chart, Actor, Now);
        if (units.Length == 0) return new([], page, size, 0);

        var today = Now.ToDay();
        var readable = WorkforceQueries.Readable(session, units, today);
        if (Search?.Trim() is { Length: > 0 } term)
        {
            // Unit and employer names live on the chart; match only against units inside the reader's scope.
            var matchingUnits = Chart.InTreeOrder()
                .Where(unit => units.Contains(unit.Id.Value) && unit.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                .Select(unit => unit.Id.Value)
                .ToArray();
            var matchingEmployers = Chart.Employers
                .Where(employer => employer.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                .Select(employer => employer.Id.Value)
                .ToArray();
            readable = readable.Where(record =>
                record.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || (matchingUnits.Length > 0 && record.Places.Any(place => matchingUnits.Contains(place.UnitId) && place.VisibleUntil >= today))
                || (matchingEmployers.Length > 0 && record.Places.Any(place => units.Contains(place.UnitId) && matchingEmployers.Contains(place.EmployerId) && place.VisibleUntil >= today)));
        }
        var total = await readable.LongCountAsync(token);
        var records = await readable.Skip((page - 1) * size).Take(size).ToListAsync(token);
        return new([.. records.Select(r => WorkforceQueries.Row(r, Chart, units, today))], page, size, total);
    }
}

public static class ListWorkersHandler
{
    public static Task<WorkerPage> Handle(ListWorkers query,
        [ReadModel(nameof(ListWorkers.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(ListWorkers.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation) =>
        session.QueryByPlanAsync(new ReadWorkerPage(chart, actor, clock.GetUtcNow(), query.Page, query.PageSize, query.Search), cancellation);
}

public static class GetWorkerHandler
{
    /// <summary>Returns nothing for a record outside the actor's scope, so that a direct URL can't confirm that it exists.</summary>
    public static async Task<WorkerDetail?> Handle(GetWorker query,
        [ReadModel(nameof(GetWorker.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(GetWorker.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [Entity(nameof(GetWorker.Worker), Required = false)] WorkerRecord? record,
        [ReadModel(nameof(GetWorker.Worker), Required = false)] EmploymentHistory? history,
        [Entity(nameof(GetWorker.Worker), Required = false)] ConfidentialDetails? details,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation)
    {
        if (record is null || history is null) return null;
        var now = clock.GetUtcNow();
        var decision = record.Decide(actor, chart, PermissionKey.WorkforceRead, now);
        if (!decision.Allowed) return null;
        var units = WorkforceQueries.ReadableUnits(chart, actor, now);
        var employees = await session.LoadManyAsync<Employee>(cancellation, history.Employments.Select(employment => Employee.Key(record.Worker, employment.Employer)).Distinct());
        var canWrite = record.Decide(actor, chart, PermissionKey.WorkforceWrite, now).Allowed;
        return new(WorkforceQueries.Row(record, chart, units, now.ToDay()), decision.Explanation,
            [.. WorkforceQueries.Entries(history, employees, chart, actor, units, canWrite, now)], details is null ? [] : [.. details.Values.Keys.Order()],
            canWrite, record.Decide(actor, chart, PermissionKey.WorkforceDisclose, now).Allowed,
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
        var now = clock.GetUtcNow();
        var units = WorkforceQueries.ReadableUnits(chart, actor, now);
        var csv = new StringBuilder("worker_id,name,units,employers,status\n");
        if (units.Length == 0) return csv.ToString();
        var records = await WorkforceQueries.Readable(session, units, now.ToDay()).ToListAsync(cancellation);
        foreach (var row in records.Select(record => WorkforceQueries.Row(record, chart, units, now.ToDay())))
            csv.Append(row.Worker).Append(',').Append(Csv(row.Name)).Append(',').Append(Csv(string.Join("; ", row.Units))).Append(',')
               .Append(Csv(string.Join("; ", row.Employers))).Append(',').Append(row.Status).Append('\n');
        return csv.ToString();
    }

    /// <summary>Quotes a field, and neutralises a leading formula character so that a spreadsheet can't run it.</summary>
    internal static string Csv(string value)
    {
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0])) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
