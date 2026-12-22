using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Workforce;
using JasperFx.Events;
using Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Attendance;

/// <summary>One week, Monday to Sunday, of the entries in units where the actor can read time. Any day of the week names it.</summary>
public record ListTime(RootOrganisationId Organisation, MembershipId Actor, DateOnly Day, int Page = 1, int PageSize = 25);

public record GetTime(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, TimeEntryId Entry);

/// <summary>One entry with the names that it refers to. The controls follow the viewer's permissions and the entry's status.</summary>
public record TimeRow(TimeEntry Entry, string WorkerName, string UnitName, bool CanChange, bool CanApprove);

/// <summary>The totals cover every page. Voided time counts in neither.</summary>
public record TimePage(DateOnly Monday, TimeRow[] Rows, int WaitingMinutes, int ApprovedMinutes, int Page, int PageSize, long Total)
{
    public int PageCount => (int)Math.Max(1, (Total + PageSize - 1) / PageSize);
}

/// <summary>One fact of an entry's stream, and who made it. A reader can see what the time was before each correction.</summary>
public record TimeChange(object Fact, string Member, DateTimeOffset At);

public record TimeDetail(TimeRow Row, string EmployerName, TimeChange[] Changes);

public static class TimeQueries
{
    public static DateOnly MondayOf(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    internal static async Task<IReadOnlyList<TimeEntry>> OverlappingAsync(this IQuerySession session, Guid employment, WorkedTime worked, CancellationToken cancellation) =>
        await session.Query<TimeEntry>().Where(entry => entry.EmploymentId == employment && entry.Status != TimeStatus.Voided
            && entry.Start < worked.End && entry.End > worked.Start).ToListAsync(cancellation);

    internal static TimeRow Row(TimeEntry entry, string? worker, TimeContext context) =>
        new(entry, worker ?? "Unknown worker", context.Chart.Find(entry.Unit)?.Name ?? "Unknown unit",
            entry.Status != TimeStatus.Voided && context.Allows(PermissionKey.AttendanceWrite, entry.Unit),
            entry.Status == TimeStatus.Recorded && context.Allows(PermissionKey.AttendanceApprove, entry.Unit));
}

public static class ListTimeHandler
{
    public static async Task<TimePage> Handle(ListTime query,
        [ReadModel(nameof(ListTime.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(ListTime.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation)
    {
        _ = new DayPeriod(query.Day);
        var now = clock.GetUtcNow();
        var (size, page) = (Math.Clamp(query.PageSize, 1, 100), Math.Max(1, query.Page));
        var monday = TimeQueries.MondayOf(query.Day);
        var sunday = monday.AddDays(6);
        Guid[] units = [.. AccessPolicy.PermittedUnits(actor, chart, PermissionKey.AttendanceRead, now).Select(unit => unit.Value)];
        if (units.Length == 0) return new(monday, [], 0, 0, page, size, 0);

        var readable = session.Query<TimeEntry>().Where(entry => units.Contains(entry.UnitId) && entry.Day >= monday && entry.Day <= sunday);
        var total = await readable.LongCountAsync(cancellation);
        var waiting = await readable.Where(entry => entry.Status == TimeStatus.Recorded).SumAsync(entry => entry.Minutes, cancellation);
        var approved = await readable.Where(entry => entry.Status == TimeStatus.Approved).SumAsync(entry => entry.Minutes, cancellation);
        var entries = await readable.OrderBy(entry => entry.Start).ThenBy(entry => entry.Id).Skip((page - 1) * size).Take(size).ToListAsync(cancellation);
        var workers = (await session.LoadManyAsync<WorkerRecord>(cancellation, entries.Select(entry => entry.WorkerId).Distinct()))
            .ToDictionary(worker => worker.Id, worker => worker.Name);
        var context = new TimeContext(chart, actor, now);
        return new(monday, [.. entries.Select(entry => TimeQueries.Row(entry, workers.GetValueOrDefault(entry.WorkerId), context))], waiting, approved, page, size, total);
    }
}

public static class GetTimeHandler
{
    /// <summary>Returns nothing for an entry outside the actor's scope, so that a direct URL can't confirm that it exists.</summary>
    public static async Task<TimeDetail?> Handle(GetTime query,
        [ReadModel(nameof(GetTime.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(GetTime.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [ReadModel(nameof(GetTime.Entry), Required = false)] TimeEntry? entry,
        [ReadModel(nameof(GetTime.Worker), Required = false)] EmploymentHistory? history,
        [Entity(nameof(GetTime.Worker), Required = false)] WorkerRecord? worker,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation)
    {
        var context = new TimeContext(chart, actor, clock.GetUtcNow());
        if (entry is null || entry.Worker != query.Worker || !context.Allows(PermissionKey.AttendanceRead, entry.Unit)) return null;
        (object Fact, MembershipId By, DateTimeOffset At)[] facts = [.. (await session.Events.FetchStreamAsync(entry.Id.Value, token: cancellation)).Select(stored => stored.Data switch
        {
            TimeRecorded e => ((object)e, e.By, e.At),
            TimeCorrected e => (e, e.By, e.At),
            TimeApproved e => (e, e.By, e.At),
            TimeVoided e => (e, e.By, e.At),
            var other => throw new InvalidOperationException($"{other.GetType().Name} doesn't belong to a time entry."),
        })];
        MembershipId[] members = [.. facts.Select(fact => fact.By).Distinct()];
        var names = (await session.Query<MemberAccess>().Where(member => member.Id.IsOneOf(members)).ToListAsync(cancellation))
            .ToDictionary(member => member.Id, member => member.DisplayName);
        var employer = history?.Find(new(entry.EmploymentId))?.Employer;
        return new(TimeQueries.Row(entry, worker?.Name, context), employer is { } id ? chart.FindEmployer(id)?.Name ?? "Unknown employer" : "Unknown employer",
            [.. facts.Select(fact => new TimeChange(fact.Fact, names.GetValueOrDefault(fact.By, "Unknown member"), fact.At))]);
    }
}
