using System.Text.Json.Serialization;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Protection;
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
/// event holds them and no list, export or worker page loads them by accident. Each value is encrypted for its
/// organisation, worker and category.
/// </summary>
public record ConfidentialDetails(Guid Id, Dictionary<DetailCategory, SealedValue> Values)
{
    public const int MaxLength = 200;

    public static SealingContext ContextOf(RootOrganisationId organisation, WorkerId worker, DetailCategory category) =>
        new(organisation, worker.Value, category.ToString());

    /// <summary>
    /// Decides whether the actor may record a detail, and returns the value to encrypt. The actor needs
    /// <see cref="PermissionKey.WorkforceWrite"/> on the worker's unit. A missing worker gets the same refusal as one
    /// outside the actor's scope, so the answer can't confirm that a worker exists.
    /// </summary>
    public static Sensitive Decide(RecordWorkerDetail command, OrganisationChart chart, MemberAccess actor, WorkforceRecord? worker, DateTimeOffset now)
    {
        if (worker is null || !AccessPolicy.Decide(actor, chart, PermissionKey.WorkforceWrite, worker.Unit, now).Allowed)
            throw new AccessDeniedException("You can't change this worker's details.");
        if (!Enum.IsDefined(command.Category))
            throw new InvalidCommandException("Choose a kind of detail from the list.");
        var value = command.Value.Reveal().Trim();
        if (value.Length is 0 or > MaxLength)
            throw new InvalidCommandException($"A detail must have 1 to {MaxLength} characters.");
        return value.Any(char.IsControl)
            ? throw new InvalidCommandException("A detail must be one line of ordinary text.")
            : new Sensitive(value);
    }

    public ConfidentialDetails With(DetailCategory category, SealedValue value) =>
        this with { Values = new(Values) { [category] = value } };
}

/// <summary>Records one confidential detail. Send it with InvokeAsync, because its value can't be serialised.</summary>
public record RecordWorkerDetail(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, DetailCategory Category, Sensitive Value);

public static class RecordWorkerDetailHandler
{
    public static async Task<IMartenOp> Handle(RecordWorkerDetail command,
        [ReadModel(nameof(RecordWorkerDetail.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(RecordWorkerDetail.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [Entity(nameof(RecordWorkerDetail.Worker), Required = false)] WorkforceRecord? worker,
        [Entity(nameof(RecordWorkerDetail.Worker), Required = false)] ConfidentialDetails? existing,
        ValueProtector protector, TimeProvider clock, CancellationToken cancellation)
    {
        var value = ConfidentialDetails.Decide(command, chart, actor, worker, clock.GetUtcNow());
        var stored = await protector.SealAsync(value, ConfidentialDetails.ContextOf(chart.Organisation, command.Worker, command.Category), cancellation);
        return existing is null
            ? MartenOps.Insert(new ConfidentialDetails(command.Worker.Value, new() { [command.Category] = stored }))
            : MartenOps.Store(existing.With(command.Category, stored));
    }
}
