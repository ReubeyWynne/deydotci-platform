namespace Deydotci.Platform.Organisations;

/// <summary>
/// One provider that people can sign in with. <see cref="Key"/> is stable: tokens and organisations' policies refer to it.
/// The identity host holds the provider's address and secret.
/// </summary>
public record IdentityProvider(string Key, string Name);

/// <summary>The providers that an organisation can choose from, by key and name, from <c>Providers</c> in the configuration.</summary>
public sealed class IdentityProviders(IEnumerable<IdentityProvider> providers)
{
    public IReadOnlyList<IdentityProvider> All { get; } = [.. providers];

    public IReadOnlyCollection<string> Keys => [.. All.Select(provider => provider.Key)];

    /// <summary>The registered providers among an identity's linked ones.</summary>
    public IdentityProvider[] Linked(IReadOnlyCollection<string> keys) => [.. All.Where(provider => keys.Contains(provider.Key))];
}
