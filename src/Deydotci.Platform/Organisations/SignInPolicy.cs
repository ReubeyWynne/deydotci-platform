using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Organisations;

/// <summary>What a session still needs before it can open an organisation. No providers means that any provider will do.</summary>
public record SignInRequirement(string[] Providers, TimeSpan? MaxAge, string Reason);

/// <summary>
/// Which sign-ins an organisation accepts. An empty provider list accepts every provider, and no maximum age accepts
/// a sign-in of any age. One sign-in must meet both rules.
/// </summary>
public record SignInPolicy(string[] Providers, int? MaxAgeMinutes)
{
    public const int ShortestMaxAge = 5;
    public const int LongestMaxAge = 30 * 24 * 60;

    /// <summary>The policy of a new organisation. It accepts every session, including the development sign-in.</summary>
    public static readonly SignInPolicy Open = new([], null);

    /// <summary>Checks a policy's own rules and puts its providers in a stable order.</summary>
    public static SignInPolicy Create(IEnumerable<string> providers, int? maxAgeMinutes, IReadOnlyCollection<string> known)
    {
        string[] chosen = [.. providers.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        if (chosen.Any(provider => !known.Contains(provider)))
            throw new InvalidCommandException("Choose only the sign-in providers that the platform trusts.");
        if (maxAgeMinutes is < ShortestMaxAge or > LongestMaxAge)
            throw new InvalidCommandException($"The maximum age of a sign-in must be between {ShortestMaxAge} and {LongestMaxAge} minutes.");
        return new(chosen, maxAgeMinutes);
    }

    /// <summary>Returns nothing when one of the session's sign-ins meets the policy, and otherwise what the session needs.</summary>
    public SignInRequirement? Check(IReadOnlyCollection<SessionAuthentication> session, DateTimeOffset now)
    {
        if (Providers.Length == 0 && MaxAgeMinutes is null) return null;
        var permitted = session.Where(sign => Providers.Length == 0 || Providers.Contains(sign.Provider)).ToArray();
        TimeSpan? maxAge = MaxAgeMinutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null;
        if (permitted.Any(sign => maxAge is null || sign.At is { } at && now - at <= maxAge)) return null;
        return new(Providers, maxAge, permitted.Length == 0
            ? "This organisation doesn't accept the way you signed in."
            : "This organisation needs a more recent sign-in.");
    }

    /// <summary>The recent sign-in that lets the session take a sensitive action here. Only an accepted provider counts.</summary>
    public SessionAuthentication? FindStepUp(IEnumerable<SessionAuthentication> session, DateTimeOffset now) =>
        StepUp.Find(session.Where(sign => Providers.Length == 0 || Providers.Contains(sign.Provider)), now);

    /// <summary>What a session needs before it can take a sensitive action here.</summary>
    public SignInRequirement StepUpRequirement() =>
        new(Providers, StepUp.Window, $"This needs a sign-in from the last {StepUp.Window.TotalMinutes:0} minutes.");
}
