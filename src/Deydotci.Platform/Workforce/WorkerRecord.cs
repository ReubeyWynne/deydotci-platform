using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Workforce;

/// <summary>
/// One stay of a worker in a unit, copied from <see cref="EmploymentHistory"/>. The unit's readers see the worker up to
/// and including <see cref="VisibleUntil"/>.
/// </summary>
public record Place(Guid UnitId, Guid EmployerId, DateOnly FirstDay, DateOnly? LastDay, DateOnly VisibleUntil);

/// <summary>
/// A person on the register. The document is mutable, so it holds the name, which no event does. It also holds the places
/// from the worker's employments, so that one query can filter by unit, sort by name and page. Every handler that appends
/// to the history stores the new places in the same transaction.
/// </summary>
public record WorkerRecord(Guid Id, string Name, Place[] Places)
{
    public WorkerId Worker => new(Id);

    /// <summary>
    /// A worker belongs to the units where they work now or later. Someone who has left every employment stays with the
    /// unit of their last day, so that a leaver doesn't vanish and an earlier unit doesn't keep them.
    /// </summary>
    public WorkerRecord PlacedBy(EmploymentHistory history)
    {
        var assignments = history.Employments.SelectMany(employment => employment.DatedAssignments().Select(dated => (employment.Employer, dated))).ToArray();
        static DateOnly Last(DayPeriod days) => days.LastDay ?? DateOnly.MaxValue;
        var final = assignments.Max(p => Last(p.dated.Days));
        return this with
        {
            Places = [.. assignments.Select(p => new Place(p.dated.Assignment.Unit.Value, p.Employer.Value, p.dated.Days.FirstDay, p.dated.Days.LastDay,
                Last(p.dated.Days) == final ? DateOnly.MaxValue : Last(p.dated.Days)))],
        };
    }

    /// <summary>The places that decide who sees the worker on the day. There is always at least one.</summary>
    public IEnumerable<Place> PlacesOn(DateOnly day) => Places.Where(place => place.VisibleUntil >= day);

    /// <summary>
    /// Decides what the actor may do with the worker: any one of the worker's units is enough. When no unit allows it,
    /// the refusal is the one for the first unit.
    /// </summary>
    public AccessDecision Decide(MemberAccess actor, OrganisationChart chart, PermissionKey permission, DateTimeOffset now) =>
        AnyOf(PlacesOn(now.ToDay()).Select(place => new OrganisationUnitId(place.UnitId)), actor, chart, permission, now);

    internal static AccessDecision AnyOf(IEnumerable<OrganisationUnitId> units, MemberAccess actor, OrganisationChart chart, PermissionKey permission, DateTimeOffset now)
    {
        var decisions = units.Select(unit => AccessPolicy.Decide(actor, chart, permission, unit, now)).ToArray();
        return Array.Find(decisions, decision => decision.Allowed) ?? decisions[0];
    }
}

public enum EmploymentStatus { Upcoming, Current, Ended }

public static class EmploymentStatuses
{
    public static EmploymentStatus StatusOn(this DayPeriod days, DateOnly day) =>
        days.Contains(day) ? EmploymentStatus.Current : days.HasEndedBy(day) ? EmploymentStatus.Ended : EmploymentStatus.Upcoming;
}

/// <summary>One page of the records that the actor may read, with the total across every page.</summary>
public record ListWorkers(RootOrganisationId Organisation, MembershipId Actor, int Page = 1, int PageSize = 25, string? Search = null);

/// <summary>
/// One worker, with their confidential details masked. The session's sign-ins decide only which controls the page
/// offers. <see cref="DiscloseWorkerDetail"/> checks them again.
/// </summary>
public record GetWorker(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, SessionAuthentication[] Session);

public record ExportWorkers(RootOrganisationId Organisation, MembershipId Actor);

/// <summary>
/// One worker in a list. The units, employers and status come only from places that the reader can see. They are the
/// current ones, or else the planned ones, or else the last.
/// </summary>
public record WorkerRow(WorkerId Worker, string Name, string[] Units, string[] Employers, EmploymentStatus Status);

public record WorkerPage(WorkerRow[] Rows, int Page, int PageSize, long Total)
{
    public int PageCount => (int)Math.Max(1, (Total + PageSize - 1) / PageSize);
}

/// <summary>One stay in a unit, as a reader of that unit sees it.</summary>
public record AssignmentEntry(OrganisationUnitId Unit, string UnitName, DayPeriod Days);

/// <summary>
/// One employment with only the assignments that the reader can see. Contracts and the employee number belong to the whole
/// employment, so everyone who sees it sees them.
/// </summary>
public record EmploymentEntry(EmploymentId Employment, EmployerId Employer, string EmployerName, string? EmployeeNumber, DatedContract[] Contracts, DayPeriod Days, EmploymentStatus Status, AssignmentEntry[] Assignments, bool CanChange);

/// <summary>
/// One worker as a member sees them. <see cref="Held"/> names the confidential details that exist, never their values.
/// <see cref="StepUp"/> is what the session still needs before it can reveal one.
/// </summary>
public record WorkerDetail(WorkerRow Row, string Explanation, EmploymentEntry[] Employments, DetailCategory[] Held, bool CanWrite, bool CanDisclose, SignInRequirement? StepUp);
