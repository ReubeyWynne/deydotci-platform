namespace Deydotci.Platform.Shared;

/// <summary>
/// A half-open period, [From, Until). A missing end means that the period has no planned end.
/// </summary>
public readonly record struct EffectivePeriod
{
    public EffectivePeriod(DateTimeOffset from, DateTimeOffset? until = null)
    {
        if (until is { } end && end <= from)
            throw new InvalidCommandException("An effective period must end after it starts.");
        From = from;
        Until = until;
    }

    public DateTimeOffset From { get; init; }
    public DateTimeOffset? Until { get; init; }

    public bool Contains(DateTimeOffset instant) => instant >= From && (Until is null || instant < Until);

    /// <summary>Ends the period at the given instant, or keeps an earlier end.</summary>
    public EffectivePeriod EndAt(DateTimeOffset instant) =>
        Until is { } end && end <= instant ? this : this with { Until = instant < From ? From : instant };
}

/// <summary>The command breaks a rule of the domain, so the platform rejects it without appending anything.</summary>
public class InvalidCommandException(string message) : Exception(message);

/// <summary>The actor has no grant that allows the operation on the target.</summary>
public class AccessDeniedException(string message) : Exception(message);
