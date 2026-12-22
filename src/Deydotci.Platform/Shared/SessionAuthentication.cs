namespace Deydotci.Platform.Shared;

/// <summary>
/// One completed sign-in within a browser session: the provider's key, and when the provider says that the person
/// authenticated. <see cref="At"/> is null when the provider didn't state a time, so it can't meet an age limit.
/// </summary>
public readonly record struct SessionAuthentication(string Provider, DateTimeOffset? At)
{
    /// <summary>The provider key of the development sign-in. No real provider can use it.</summary>
    public const string Development = "development";
}

/// <summary>
/// The extra proof that a sensitive action needs: a provider authenticated the person a few minutes ago. An open
/// session alone isn't enough, because somebody else may be using the person's browser.
/// </summary>
public static class StepUp
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The most recent sign-in that proves it, or nothing. A sign-in with no stated time or a time in the future fails.
    /// The development sign-in fails too, because no provider verified it.
    /// </summary>
    public static SessionAuthentication? Find(IEnumerable<SessionAuthentication> session, DateTimeOffset now) =>
        session.Where(sign => sign.Provider != SessionAuthentication.Development && sign.At is { } at && at <= now && now - at <= Window)
            .OrderByDescending(sign => sign.At)
            .Select(sign => (SessionAuthentication?)sign)
            .FirstOrDefault();
}
