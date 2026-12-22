using System.Text.Json.Serialization;
using JasperFx.Events.Aggregation;
using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Workforce;

public record Assignment(AssignmentId Id, OrganisationUnitId Unit, DateOnly FirstDay);

/// <summary>One assignment with the days that it covers.</summary>
public readonly record struct DatedAssignment(Assignment Assignment, DayPeriod Days);

/// <summary>
/// One continuous engagement with one employer. Its assignments follow each other without a gap, so the worker always has
/// exactly one unit in it. The first assignment starts with the employment. Contracts can leave a gap, because a fixed term
/// can run out before the next contract is agreed.
/// </summary>
public record Employment(EmploymentId Id, EmployerId Employer, DayPeriod Days, Assignment[] Assignments, Contract[]? Agreed = null)
{
    /// <summary>The contracts in the order of their first days. A new employment has none.</summary>
    [JsonIgnore] public Contract[] Contracts => Agreed ?? [];

    /// <summary>Each contract lasts until its own last day, the day before the next one or the end of the employment, whichever comes first.</summary>
    public IEnumerable<DatedContract> DatedContracts() => Contracts.Select((contract, i) =>
        new DatedContract(contract, new(contract.FirstDay,
            new[] { contract.LastDay, i + 1 < Contracts.Length ? Contracts[i + 1].FirstDay.AddDays(-1) : null, Days.LastDay }.Min())));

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

    public EmploymentHistory Apply(ContractAgreed e) =>
        Change(e.Employment, employment => employment with { Agreed = [.. employment.Contracts, new(e.Contract, e.Kind, e.WeeklyHours, e.FirstDay, e.LastDay)] });

    /// <summary>A move or a contract that was planned for after the last day never happens.</summary>
    public EmploymentHistory Apply(EmploymentEnded e) =>
        Change(e.Employment, employment => employment with
        {
            Days = new(employment.Days.FirstDay, e.LastDay),
            Assignments = [.. employment.Assignments.Where(assignment => assignment.FirstDay <= e.LastDay)],
            Agreed = [.. employment.Contracts.Where(contract => contract.FirstDay <= e.LastDay)],
        });

    /// <summary>The history after facts that aren't stored yet.</summary>
    public EmploymentHistory After(IEnumerable<object> facts) => facts.Aggregate(this, (history, fact) => fact switch
    {
        EmploymentStarted e => history.Apply(e),
        WorkerAssigned e => history.Apply(e),
        ContractAgreed e => history.Apply(e),
        EmploymentEnded e => history.Apply(e),
        _ => throw new ArgumentException($"{fact.GetType().Name} doesn't change an employment.", nameof(facts)),
    });

    public Employment? Find(EmploymentId id) => Array.Find(Employments, employment => employment.Id == id);

    private EmploymentHistory Change(EmploymentId id, Func<Employment, Employment> change) =>
        this with { Employments = [.. Employments.Select(employment => employment.Id == id ? change(employment) : employment)] };
}
