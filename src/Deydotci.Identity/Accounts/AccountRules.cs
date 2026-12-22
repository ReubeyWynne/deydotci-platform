using Deydotci.Identity.SignIn;

namespace Deydotci.Identity.Accounts;

/// <summary>The decisions about accounts and links. They read and write nothing.</summary>
public static class AccountRules
{
    public const int LongestName = 80;

    /// <summary>The same rule as the platform's own names, so that an account can always join an organisation.</summary>
    public static string Name(string? name) => (name ?? "").Trim() is { Length: > 0 and <= LongestName } trimmed ? trimmed
        : throw new RefusedException(StatusCodes.Status400BadRequest, $"Your name must have 1 to {LongestName} characters.");

    /// <summary>
    /// Links a provider account to a person whose session is open. A linked account can meet every later step-up, so the
    /// link needs a recent sign-in of the person themselves. Otherwise anyone at an unlocked browser could link their own
    /// account and pass step-up with it. It returns nothing for a repeat.
    /// </summary>
    public static ProviderBinding? Link(ProviderBinding? existing, ProviderAccount provider, Guid account, IEnumerable<CompletedSignIn> session, DateTimeOffset now)
    {
        if (StepUp.Find(session, now) is null) throw new RefusedException(StatusCodes.Status403Forbidden, "Sign in again before you link another provider.");
        if (existing is null) return Bind(provider, account, now);
        return existing.AccountId == account ? null : throw new RefusedException(StatusCodes.Status409Conflict, "That sign-in already belongs to another account.");
    }

    public static ProviderBinding Bind(ProviderAccount provider, Guid account, DateTimeOffset now) =>
        new(provider.Key, account, provider.Provider, provider.Issuer, provider.Subject, now);
}

/// <summary>Ends a request with a page that says why.</summary>
public sealed class RefusedException(int status, string message) : Exception(message)
{
    public int Status => status;
}
