using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Marten;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Workforce;

/// <summary>
/// A worker as one employer knows them. The number stays the same when the worker returns to that employer. It identifies
/// a person, so it lives in a document that can be corrected and erased, and in no event. A unique index keeps two workers
/// of one employer from sharing a number.
/// </summary>
public record Employee(string Id, Guid WorkerId, Guid EmployerId, string Number)
{
    public const int MaxLength = 20;

    public static string Key(WorkerId worker, EmployerId employer) => $"{worker}:{employer}";

    /// <summary>
    /// Returns the document to store, or nothing when the worker already has the number. The actor needs authority over an
    /// employment of the worker with that employer.
    /// </summary>
    public static Employee? Decide(SetEmployeeNumber command, WorkerContext context, Employee? existing, bool taken)
    {
        context.RequireWriteWith(command.Employer);
        var number = Normalise(command.Number);
        if (number.Length is 0 or > MaxLength || !number.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '/' or '.'))
            throw new InvalidCommandException($"An employee number must have 1 to {MaxLength} letters, digits, hyphens, slashes or full stops.");
        if (existing?.Number == number) return null;
        if (taken)
            throw new InvalidCommandException("Another worker of this employer already has that number.");
        return existing is null ? new(command.Employee, command.Worker.Value, command.Employer.Value, number) : existing with { Number = number };
    }

    /// <summary>Capital letters, so that a12 and A12 are one number.</summary>
    public static string Normalise(string number) => number.Trim().ToUpperInvariant();
}

/// <summary>Sets or corrects the number by which an employer knows the worker.</summary>
public record SetEmployeeNumber(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, EmployerId Employer, string Number)
{
    public string Employee => Workforce.Employee.Key(Worker, Employer);
}

public static class SetEmployeeNumberHandler
{
    public static async Task<IMartenOp> Handle(SetEmployeeNumber command,
        [ReadModel(nameof(SetEmployeeNumber.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(SetEmployeeNumber.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [ReadModel(nameof(SetEmployeeNumber.Worker), Required = false)] EmploymentHistory? history,
        [Entity(nameof(SetEmployeeNumber.Worker), Required = false)] WorkerRecord? record,
        [Entity(nameof(SetEmployeeNumber.Employee), Required = false)] Employee? existing,
        IQuerySession session, TimeProvider clock, CancellationToken cancellation)
    {
        // The index has the last word when two workers get one number at the same time. This check gives a clearer answer.
        var number = Employee.Normalise(command.Number);
        var taken = await session.Query<Employee>().AnyAsync(other => other.EmployerId == command.Employer.Value && other.Number == number && other.WorkerId != command.Worker.Value, cancellation);
        return Employee.Decide(command, new(chart, actor, record, history, clock.GetUtcNow()), existing, taken) switch
        {
            null => MartenOps.Nothing(),
            var employee when existing is null => MartenOps.Insert(employee),
            var employee => MartenOps.Store(employee),
        };
    }
}
