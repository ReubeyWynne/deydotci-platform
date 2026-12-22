namespace Deydotci.Platform.Api.Contracts;

// Every ID in these contracts is opaque text. A client passes it back as it came. Only the API reads it.

/// <summary>A provider that people can sign in with, and whether it is linked to the signed-in account.</summary>
public sealed record ProviderView(string Key, string Name, bool Linked);

public sealed record AccountView(string Id, string DisplayName);

public sealed record MembershipView(string Organisation, string Name, StorageKind Storage);

/// <summary>
/// Who is signed in, and what they can open. <see cref="DevelopmentAccounts"/> is null unless the development sign-in
/// is on.
/// </summary>
public sealed record SessionView(AccountView? Account, MembershipView[] Organisations, ProviderView[] Providers, AccountView[]? DevelopmentAccounts);

public sealed record DevelopmentSignIn(string Account);

/// <summary>The outcome of a sign-in at a provider: a path to open, or a provider account that needs confirmation.</summary>
public sealed record SignInAnswer(string? ReturnTo, UnknownSignIn? Unknown);

/// <summary>
/// A provider account that no identity holds. <see cref="Current"/> is the signed-in account that it can be linked to.
/// <see cref="Account"/> identifies the provider account, so that a submitted form can't confirm another one.
/// </summary>
public sealed record UnknownSignIn(string Account, ProviderView Provider, string? Name, AccountView? Current);

public sealed record RegisterAccount(string Account, string Name);

/// <summary>Links the provider account to an identity. Both IDs are the ones that the person saw.</summary>
public sealed record LinkAccount(string Account, string Identity);
