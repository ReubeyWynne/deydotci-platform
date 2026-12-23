using Deydotci.Platform.Shared;

namespace Deydotci.Platform.Organisations;

/// <summary>
/// One provider that people can sign in with. <see cref="Key"/> is stable: tokens and organisations' policies refer to it.
/// The identity host holds the provider's address and secret.
/// </summary>
public record IdentityProvider(string Key, string Name);

/// <summary>
/// The providers of every customer, by key and name, from <c>Providers</c> in the configuration. The whole list never
/// leaves the platform, because one customer's provider would tell another customer that the first exists.
/// </summary>
public sealed class IdentityProviders(IEnumerable<IdentityProvider> providers)
{
    private readonly IdentityProvider[] all = [.. providers];

    /// <summary>Whether anybody can sign in through a provider at all.</summary>
    public bool Any => all.Length > 0;

    /// <summary>The registered providers among these keys, such as an identity's linked ones.</summary>
    public IdentityProvider[] Of(IReadOnlyCollection<string> keys) => [.. all.Where(provider => keys.Contains(provider.Key))];

    /// <summary>
    /// The providers that a member can choose for their organisation: the ones that it accepts already, and the ones that
    /// the member has linked. The member knows about both.
    /// </summary>
    public IdentityProvider[] ChoicesFor(SignInPolicy policy, IReadOnlyCollection<string> linked) => Of([.. policy.Providers, .. linked]);

    /// <summary>
    /// The provider that a new organisation accepts: the one that its founder signed in with last. There is none after a
    /// development sign-in.
    /// </summary>
    public string? OfFounder(IEnumerable<SessionAuthentication> session) =>
        session.Where(sign => all.Any(provider => provider.Key == sign.Provider))
            .OrderByDescending(sign => sign.At ?? DateTimeOffset.MinValue).Select(sign => sign.Provider).FirstOrDefault();
}
