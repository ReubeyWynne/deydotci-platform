using System.Text.Json.Serialization;
using Deydotci.Platform.Access;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Wolverine.Marten;
using Wolverine.Persistence;
using Wolverine.Persistence.EventSourcing;

namespace Deydotci.Platform.Workforce;

[JsonConverter(typeof(JsonStringEnumConverter<ContractKind>))]
public enum ContractKind { Permanent, FixedTerm, Casual }

/// <summary>
/// The agreed terms of an employment from a day. <see cref="LastDay"/> is the agreed end of a fixed term. Pay isn't here,
/// because it is confidential and events can't be changed.
/// </summary>
public record Contract(ContractId Id, ContractKind Kind, decimal WeeklyHours, DateOnly FirstDay, DateOnly? LastDay);

/// <summary>One contract with the days that it covers.</summary>
public readonly record struct DatedContract(Contract Contract, DayPeriod Days);

/// <summary>
/// Agrees the terms of an employment from a day: its first contract, a renewal or a change of terms. An earlier contract
/// ends the day before at the latest.
/// </summary>
public record AgreeContract(RootOrganisationId Organisation, MembershipId Actor, WorkerId Worker, EmploymentId Employment,
    ContractId Contract, ContractKind Kind, decimal WeeklyHours, DateOnly FirstDay, DateOnly? LastDay = null);

/// <summary>Pure decisions about contracts.</summary>
public static class ContractTerms
{
    public const decimal HoursInAWeek = 168;

    /// <summary>Returns the fact to append, or none for an identical retry.</summary>
    public static object[] Agree(AgreeContract command, WorkerContext context)
    {
        var employment = context.Writable(command.Employment);
        var contract = new Contract(command.Contract, command.Kind, command.WeeklyHours, command.FirstDay, command.LastDay);
        if (Array.Find(employment.Contracts, existing => existing.Id == command.Contract) is { } existing)
            return existing == contract ? [] : throw new InvalidCommandException("The contract already exists.");

        _ = new DayPeriod(command.FirstDay, command.LastDay);
        if (!Enum.IsDefined(command.Kind))
            throw new InvalidCommandException("Choose a kind of contract from the list.");
        if (command.Kind == ContractKind.FixedTerm != command.LastDay is not null)
            throw new InvalidCommandException(command.Kind == ContractKind.FixedTerm ? "A fixed-term contract needs a last day." : "Only a fixed-term contract has a last day.");
        if (command.WeeklyHours is < 0 or > HoursInAWeek || decimal.Round(command.WeeklyHours, 2) != command.WeeklyHours)
            throw new InvalidCommandException($"Weekly hours must be from 0 to {HoursInAWeek}, with at most two decimal places.");
        if (command.WeeklyHours == 0 && command.Kind != ContractKind.Casual)
            throw new InvalidCommandException("Only a casual contract can guarantee no hours.");

        if (command.FirstDay < employment.Days.FirstDay)
            throw new InvalidCommandException($"The employment starts on {employment.Days.FirstDay:yyyy-MM-dd}. Choose that day or a later one.");
        if (employment.Days.HasEndedBy(command.FirstDay))
            throw new InvalidCommandException($"The employment ends on {employment.Days.LastDay:yyyy-MM-dd}. Choose an earlier day.");
        if (employment.Contracts is [.., var latest] && command.FirstDay <= latest.FirstDay)
            throw new InvalidCommandException($"The latest contract starts on {latest.FirstDay:yyyy-MM-dd}. Choose a later day.");
        return [new ContractAgreed(command.Employment, command.Contract, command.Kind, command.WeeklyHours, command.FirstDay, command.LastDay, command.Actor, context.Now)];
    }
}

public static class AgreeContractHandler
{
    [Emits(typeof(ContractAgreed))]
    public static Events Handle(AgreeContract command,
        [ReadModel(nameof(AgreeContract.Organisation), OnMissing = OnMissing.ThrowException)] OrganisationChart chart,
        [ReadModel(nameof(AgreeContract.Actor), OnMissing = OnMissing.ThrowException)] MemberAccess actor,
        [WriteModel(nameof(AgreeContract.Worker), Required = false)] EmploymentHistory? history,
        [Entity(nameof(AgreeContract.Worker), Required = false)] WorkerRecord? record,
        TimeProvider clock) =>
        [.. ContractTerms.Agree(command, new(chart, actor, record, history, clock.GetUtcNow()))];
}
