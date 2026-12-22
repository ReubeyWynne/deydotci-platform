using JasperFx.Events.Aggregation;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Workforce;

public record Assignment(AssignmentId Id, OrganisationUnitId Unit, DateOnly FirstDay);

/// <summary>One assignment with the days that it covers.</summary>
public readonly record struct DatedAssignment(Assignment Assignment, DayPeriod Days);

/// <summary>
/// One continuous engagement with one employer. Its assignments follow each other without a gap, so the worker always has
/// exactly one unit in it. The first assignment starts with the employment.
/// </summary>
public record Employment(EmploymentId Id, EmployerId Employer, DayPeriod Days, Assignment[] Assignments)
{
    /// <summary>Each assignment lasts until the day before the next one, and the last one as long as the employment.</summary>
    public IEnumerable<DatedAssignment> DatedAssignments() => Assignments.Select((assignment, i) =>
        new DatedAssignment(assignment, new(assignment.FirstDay, i + 1 < Assignments.Length ? Assignments[i + 1].FirstDay.AddDays(-1) : Days.LastDay)));

    /// <summary>The units where the worker works now or later in this employment, or worked last when it has ended.</summary>
    public IEnumerable<OrganisationUnitId> UnitsOn(DateOnly day) =>
        DatedAssignments().Where((dated, i) => i == Assignments.Length - 1 || !dated.Days.HasEndedBy(day)).Select(dated => dated.Assignment.Unit);
}

/// <summary>
/// Every employment of one worker, concurrent ones included. Marten builds it from the worker's stream. One stream for
/// each worker lets a decision see every employment, and two changes at the same time can't both commit.
/// </summary>
public record EmploymentHistory(WorkerId Id, Employment[] Employments) : IdentifiedBy<WorkerId>
{
    public static EmploymentHistory Create(WorkerRegistered e) => new(e.Worker, []);

    public EmploymentHistory Apply(EmploymentStarted e) =>
        this with { Employments = [.. Employments, new(e.Employment, e.Employer, new(e.FirstDay), [])] };

    public EmploymentHistory Apply(WorkerAssigned e) =>
        Change(e.Employment, employment => employment with { Assignments = [.. employment.Assignments, new(e.Assignment, e.Unit, e.FirstDay)] });

    /// <summary>A move that was planned for after the last day never happens.</summary>
    public EmploymentHistory Apply(EmploymentEnded e) =>
        Change(e.Employment, employment => employment with
        {
            Days = new(employment.Days.FirstDay, e.LastDay),
            Assignments = [.. employment.Assignments.Where(assignment => assignment.FirstDay <= e.LastDay)],
        });

    /// <summary>The history after facts that aren't stored yet.</summary>
    public EmploymentHistory After(IEnumerable<object> facts) => facts.Aggregate(this, (history, fact) => fact switch
    {
        EmploymentStarted e => history.Apply(e),
        WorkerAssigned e => history.Apply(e),
        EmploymentEnded e => history.Apply(e),
        _ => throw new ArgumentException($"{fact.GetType().Name} doesn't change an employment.", nameof(facts)),
    });

    public Employment? Find(EmploymentId id) => Array.Find(Employments, employment => employment.Id == id);

    private EmploymentHistory Change(EmploymentId id, Func<Employment, Employment> change) =>
        this with { Employments = [.. Employments.Select(employment => employment.Id == id ? change(employment) : employment)] };
}
