using System.Text.Json.Serialization;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Workforce;

/// <summary>The kinds of confidential detail. A disclosure reveals one, and its audit record names it.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DetailCategory>))]
public enum DetailCategory { HomeAddress, BankAccount, NationalId }

/// <summary>
/// One worker's confidential details, keyed by the worker's ID. They live in a mutable document of their own, so no
/// event holds them and no list, export or worker page loads them by accident.
/// </summary>
public record ConfidentialDetails(Guid Id, Dictionary<DetailCategory, string> Values)
{
    public const int MaxLength = 200;

    /// <summary>
    /// Records or replaces one detail. The actor needs <see cref="PermissionKey.WorkforceWrite"/> on the worker's unit.
    /// A missing worker gets the same refusal as one outside the actor's scope, so the answer can't confirm that a worker exists.
    /// It returns nothing when the value is already the stored one.
    /// </summary>
    public static ConfidentialDetails? Decide(RecordWorkerDetail command, OrganisationChart chart, MemberAccess actor,
        WorkforceRecord? worker, ConfidentialDetails? existing, DateTimeOffset now)
    {
        if (worker is null || !AccessPolicy.Decide(actor, chart, PermissionKey.WorkforceWrite, worker.Unit, now).Allowed)
            throw new AccessDeniedException("You can't change this worker's details.");
        if (!Enum.IsDefined(command.Category))
            throw new InvalidCommandException("Choose a kind of detail from the list.");
        var value = command.Value.Reveal().Trim();
        if (value.Length is 0 or > MaxLength)
            throw new InvalidCommandException($"A detail must have 1 to {MaxLength} characters.");
        // PostgreSQL can't store some control characters in JSON. Its error quotes the text around them, so a failed
        // save would copy the value into the log.
        if (value.Any(char.IsControl))
            throw new InvalidCommandException("A detail must be one line of ordinary text.");
        if (existing?.Values.GetValueOrDefault(command.Category) == value) return null;
        return new(worker.Id, new(existing?.Values ?? []) { [command.Category] = value });
    }
}

/// <summary>Records one confidential detail. Send it with InvokeAsync, because its value can't be serialised.</summary>
public record RecordWorkerDetail(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, DetailCategory Category, Sensitive Value);

public static class RecordWorkerDetailHandler
{
    public static IMartenOp Handle(RecordWorkerDetail command,
        [ReadModel(nameof(RecordWorkerDetail.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(RecordWorkerDetail.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [Entity(nameof(RecordWorkerDetail.Worker), Required = false)] WorkforceRecord? worker,
        [Entity(nameof(RecordWorkerDetail.Worker), Required = false)] ConfidentialDetails? existing,
        TimeProvider clock) =>
        ConfidentialDetails.Decide(command, chart, actor, worker, existing, clock.GetUtcNow()) switch
        {
            null => MartenOps.Nothing(),
            var details when existing is null => MartenOps.Insert(details),
            var details => MartenOps.Store(details),
        };
}
