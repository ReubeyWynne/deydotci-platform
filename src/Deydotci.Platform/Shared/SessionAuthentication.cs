namespace Deydotci.Platform.Shared;

/// <summary>
/// One completed sign-in within a browser session: the provider's key, and when the provider says that the person
/// authenticated. <see cref="At"/> is null when the provider didn't state a time, so it can't meet an age limit.
/// </summary>
public readonly record struct SessionAuthentication(string Provider, DateTimeOffset? At);
