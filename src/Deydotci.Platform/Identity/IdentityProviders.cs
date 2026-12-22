namespace Deydotci.Platform.Identity;

/// <summary>
/// One OpenID Connect provider that the host trusts. <see cref="Key"/> is stable: sign-in URLs, sessions and
/// organisations' policies refer to it.
/// </summary>
public record IdentityProvider(string Key, string Name);

/// <summary>The registered providers. The host reads them from configuration at start-up.</summary>
public sealed class IdentityProviders(IEnumerable<IdentityProvider> providers)
{
    public IReadOnlyList<IdentityProvider> All { get; } = [.. providers];

    public IReadOnlyCollection<string> Keys => [.. All.Select(provider => provider.Key)];

    public IdentityProvider? Find(string? key) => All.FirstOrDefault(provider => provider.Key == key);

    /// <summary>The registered providers among an identity's linked ones.</summary>
    public IdentityProvider[] Linked(IReadOnlyCollection<string> keys) => [.. All.Where(provider => keys.Contains(provider.Key))];

    public string NameOf(string key) => Find(key)?.Name ?? key;
}
