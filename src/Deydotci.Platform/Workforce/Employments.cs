using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Workforce;

/// <summary>Registers a person with their first employment and its first assignment, so that every worker has a unit.</summary>
public record RegisterWorker(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, string Name,
    EmploymentId Employment, EmployerId Employer, AssignmentId Assignment, OrganisationUnitId Unit, DateOnly FirstDay);

/// <summary>Starts another employment of a registered worker: a second job, or a return to an earlier employer.</summary>
public record StartEmployment(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker,
    EmploymentId Employment, EmployerId Employer, AssignmentId Assignment, OrganisationUnitId Unit, DateOnly FirstDay);

/// <summary>Assigns the worker to another unit from a day. The current assignment ends the day before.</summary>
public record MoveWorker(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker,
    EmploymentId Employment, AssignmentId Assignment, OrganisationUnitId Unit, DateOnly FirstDay);

/// <summary>Ends one employment, or corrects the last day of one that ended. The worker's other employments stay as they are.</summary>
public record EndEmployment(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, EmploymentId Employment, DateOnly LastDay);

/// <summary>What a decision about a worker reads: the organisation, the actor, the worker if there is one, and the time.</summary>
public readonly record struct WorkerContext(OrganisationChart Chart, MemberAccess Actor, WorkerRecord? Record, EmploymentHistory? History, DateTimeOffset Now)
{
    /// <summary>
    /// The history of a worker whom the actor may change. A missing worker gets the same refusal as one outside the
    /// actor's scope, so the answer can't confirm that a worker exists.
    /// </summary>
    public EmploymentHistory Writable() =>
        Record is not null && History is not null && Record.Decide(Actor, Chart, PermissionKey.WorkforceWrite, Now).Allowed ? History : throw Hidden();

    /// <summary>
    /// An employment that the actor may change. Authority over the worker isn't enough, or North could end a job in South.
    /// </summary>
    public Employment Writable(EmploymentId id) =>
        Writable().Find(id) is { } employment && CanWrite(employment) ? employment : throw Hidden();

    /// <summary>Requires an employment with the employer that the actor may change.</summary>
    public void RequireWriteWith(EmployerId employer)
    {
        if (!Writable().Employments.Where(employment => employment.Employer == employer).Any(CanWrite)) throw Hidden();
    }

    private bool CanWrite(Employment employment) =>
        WorkerRecord.AnyOf(employment.UnitsOn(Now.ToDay()), Actor, Chart, PermissionKey.WorkforceWrite, Now).Allowed;

    public void RequireWriteOn(OrganisationUnitId unit) => AccessPolicy.Decide(Actor, Chart, PermissionKey.WorkforceWrite, unit, Now).ThrowIfDenied();

    private static AccessDeniedException Hidden() => new("You can't change this worker's employments.");
}

/// <summary>
/// Pure decisions about employments. Each returns the facts to append. An identical retry of a command that already
/// committed returns none.
/// </summary>
public static class Employments
{
    /// <summary>Returns the new record and the facts of its stream, or nothing for a retry.</summary>
    public static (WorkerRecord Record, object[] Facts)? Register(RegisterWorker command, WorkerContext context)
    {
        context.RequireWriteOn(command.Unit);
        var name = command.Name.Trim();
        if (context.History is { } history)
            return context.Record?.Name == name && IsFirst(history.Employments[0], command.Employer, command.Unit, command.FirstDay)
                ? null
                : throw new InvalidCommandException("The worker already exists.");
        if (name.Length is 0 or > 120)
            throw new InvalidCommandException("A name must have 1 to 120 characters.");
        var registered = new WorkerRegistered(command.Worker, command.Actor, context.Now);
        var empty = EmploymentHistory.Create(registered);
        var facts = Begin(empty, command.Employment, command.Employer, command.Assignment, command.Unit, command.FirstDay, context);
        return (new WorkerRecord(command.Worker.Value, name, []).PlacedBy(empty.After(facts)), [registered, .. facts]);
    }

    /// <summary>
    /// The actor needs authority over the worker as well as the unit. Otherwise an editor in South could reach a worker's
    /// confidential details in North by giving them a job in South.
    /// </summary>
    public static object[] Start(StartEmployment command, WorkerContext context)
    {
        var history = context.Writable();
        context.RequireWriteOn(command.Unit);
        if (history.Find(command.Employment) is { } existing)
            return IsFirst(existing, command.Employer, command.Unit, command.FirstDay) ? [] : throw new InvalidCommandException("The employment already exists.");
        return Begin(history, command.Employment, command.Employer, command.Assignment, command.Unit, command.FirstDay, context);
    }

    /// <summary>The actor needs authority over both units, because the move gives the new unit's readers access to the worker.</summary>
    public static object[] Move(MoveWorker command, WorkerContext context)
    {
        var employment = context.Writable(command.Employment);
        context.RequireWriteOn(command.Unit);
        if (Array.Find(employment.Assignments, assignment => assignment.Id == command.Assignment) is { } existing)
            return existing.Unit == command.Unit && existing.FirstDay == command.FirstDay ? [] : throw new InvalidCommandException("The assignment already exists.");
        var last = employment.Assignments[^1];
        if (last.Unit == command.Unit)
            throw new InvalidCommandException("The worker's latest assignment is already in that unit.");
        if (command.FirstDay <= last.FirstDay)
            throw new InvalidCommandException($"The worker's latest assignment starts on {last.FirstDay:yyyy-MM-dd}. Choose a later day.");
        if (employment.Days.HasEndedBy(command.FirstDay))
            throw new InvalidCommandException($"The employment ends on {employment.Days.LastDay:yyyy-MM-dd}. Choose an earlier day.");
        _ = new DayPeriod(command.FirstDay);
        return [new WorkerAssigned(command.Employment, command.Assignment, command.Unit, command.FirstDay, command.Actor, context.Now)];
    }

    public static object[] End(EndEmployment command, WorkerContext context)
    {
        var employment = context.Writable(command.Employment);
        if (employment.Days.LastDay == command.LastDay) return [];
        RejectOverlap(context.History!, employment.Id, employment.Employer, new(employment.Days.FirstDay, command.LastDay));
        return [new EmploymentEnded(command.Employment, command.LastDay, command.Actor, context.Now)];
    }

    private static object[] Begin(EmploymentHistory history, EmploymentId id, EmployerId employer, AssignmentId assignment, OrganisationUnitId unit, DateOnly firstDay, WorkerContext context)
    {
        if (context.Chart.FindEmployer(employer) is null)
            throw new InvalidCommandException("The employer isn't in this organisation.");
        RejectOverlap(history, id, employer, new(firstDay));
        return [new EmploymentStarted(id, employer, firstDay, context.Actor.Membership, context.Now),
            new WorkerAssigned(id, assignment, unit, firstDay, context.Actor.Membership, context.Now)];
    }

    /// <summary>A worker can have several employers at once, and one continuous employment with each at a time.</summary>
    private static void RejectOverlap(EmploymentHistory history, EmploymentId id, EmployerId employer, DayPeriod days)
    {
        if (history.Employments.Any(other => other.Id != id && other.Employer == employer && other.Days.Overlaps(days)))
            throw new InvalidCommandException("The worker already has an employment with this employer in that period.");
    }

    private static bool IsFirst(Employment employment, EmployerId employer, OrganisationUnitId unit, DateOnly firstDay) =>
        employment.Employer == employer && employment.Days.FirstDay == firstDay && employment.Assignments[0].Unit == unit;
}

public static class RegisterWorkerHandler
{
    [Emits(typeof(WorkerRegistered), typeof(EmploymentStarted), typeof(WorkerAssigned))]
    public static IEnumerable<IMartenOp> Handle(RegisterWorker command,
        [ReadModel(nameof(RegisterWorker.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(RegisterWorker.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [ReadModel(nameof(RegisterWorker.Worker), Required = false)] EmploymentHistory? history,
        [Entity(nameof(RegisterWorker.Worker), Required = false)] WorkerRecord? record,
        TimeProvider clock)
    {
        if (Employments.Register(command, new(chart, actor, record, history, clock.GetUtcNow())) is not { } registered) yield break;
        yield return MartenOps.StartStream<EmploymentHistory>(command.Worker.Value, registered.Facts);
        yield return MartenOps.Insert(registered.Record);
    }
}

// The three handlers below append to the worker's stream at the version that they loaded, and store the places that follow
// from it in the same transaction. A concurrent change to the same worker therefore fails both.

public static class StartEmploymentHandler
{
    [Emits(typeof(EmploymentStarted), typeof(WorkerAssigned))]
    public static (Events, IMartenOp) Handle(StartEmployment command,
        [ReadModel(nameof(StartEmployment.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(StartEmployment.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [WriteModel(nameof(StartEmployment.Worker), Required = false)] EmploymentHistory? history,
        [Entity(nameof(StartEmployment.Worker), Required = false)] WorkerRecord? record,
        TimeProvider clock)
    {
        var context = new WorkerContext(chart, actor, record, history, clock.GetUtcNow());
        return EmploymentChange.Of(context, Employments.Start(command, context));
    }
}

public static class MoveWorkerHandler
{
    [Emits(typeof(WorkerAssigned))]
    public static (Events, IMartenOp) Handle(MoveWorker command,
        [ReadModel(nameof(MoveWorker.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(MoveWorker.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [WriteModel(nameof(MoveWorker.Worker), Required = false)] EmploymentHistory? history,
        [Entity(nameof(MoveWorker.Worker), Required = false)] WorkerRecord? record,
        TimeProvider clock)
    {
        var context = new WorkerContext(chart, actor, record, history, clock.GetUtcNow());
        return EmploymentChange.Of(context, Employments.Move(command, context));
    }
}

public static class EndEmploymentHandler
{
    [Emits(typeof(EmploymentEnded))]
    public static (Events, IMartenOp) Handle(EndEmployment command,
        [ReadModel(nameof(EndEmployment.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(EndEmployment.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [WriteModel(nameof(EndEmployment.Worker), Required = false)] EmploymentHistory? history,
        [Entity(nameof(EndEmployment.Worker), Required = false)] WorkerRecord? record,
        TimeProvider clock)
    {
        var context = new WorkerContext(chart, actor, record, history, clock.GetUtcNow());
        return EmploymentChange.Of(context, Employments.End(command, context));
    }
}

internal static class EmploymentChange
{
    /// <summary>The effects of a decision: its facts, and the record with the places that follow from them.</summary>
    public static (Events, IMartenOp) Of(WorkerContext context, object[] facts) =>
        facts.Length == 0 ? ([], MartenOps.Nothing()) : ([.. facts], MartenOps.Store(context.Record!.PlacedBy(context.History!.After(facts))));
}
