namespace Deydotci.Platform.Api.Contracts;

// Every ID in these contracts is opaque text. A client passes it back as it came. Only the API reads it.

/// <summary>A provider that people can sign in with, and whether it is linked to the signed-in account.</summary>
public sealed record ProviderView(string Key, string Name, bool Linked);

public sealed record AccountView(string Id, string DisplayName);

public sealed record MembershipView(string Organisation, string Name, StorageKind Storage);

/// <summary>Who is signed in, and what they can open. Without an access token, only the providers are there.</summary>
public sealed record SessionView(AccountView? Account, MembershipView[] Organisations, ProviderView[] Providers);
