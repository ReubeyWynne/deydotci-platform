namespace Deydotci.Platform.Api.Contracts;

// Every ID in these contracts is opaque text. A client passes it back as it came. Only the API reads it.

/// <summary>A provider that people can sign in with, and whether it is linked to the signed-in account.</summary>
public sealed record ProviderView(string Key, string Name, bool Linked);

public sealed record AccountView(string Id, string DisplayName);

public sealed record MembershipView(string Organisation, string Name, StorageKind Storage);

/// <summary>Who is signed in, what they can open and which providers are linked to their account. Without an access token, it is empty.</summary>
public sealed record SessionView(AccountView? Account, MembershipView[] Organisations, ProviderView[] LinkedProviders);
