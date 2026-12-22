using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Wolverine.Marten;
using Wolverine.Persistence;

namespace Deydotci.Platform.Identity;

/// <summary>An account at a trusted issuer. The pair identifies it, and an email address never does.</summary>
public record ProviderAccount(string Provider, string Issuer, string Subject)
{
    /// <summary>A stable key for the issuer and subject. The issuer's length keeps two different pairs from joining into the same text.</summary>
    [JsonIgnore]
    public Guid Key => new(SHA256.HashData(Encoding.UTF8.GetBytes($"{Issuer.Length}:{Issuer}{Subject}")).AsSpan(..16));
}

/// <summary>
/// The verified link from one provider account to one identity. Each link is its own document, keyed by the account,
/// so of two identities that claim one account at the same time, only one insert succeeds.
/// </summary>
public record ProviderBinding(Guid Id, Guid IdentityKey, string Provider, string Issuer, string Subject, DateTimeOffset VerifiedAt)
{
    [JsonIgnore] public IdentityId Identity => new(IdentityKey);

    /// <summary>Links an account to an identity. It returns nothing for a repeat, and rejects an account that another identity holds.</summary>
    public static ProviderBinding? Decide(ProviderBinding? existing, ProviderAccount account, IdentityId identity, DateTimeOffset now)
    {
        if (existing is null) return new(account.Key, identity.Value, account.Provider, account.Issuer, account.Subject, now);
        return existing.Identity == identity
            ? null
            : throw new InvalidCommandException("That sign-in already belongs to another account.");
    }
}

/// <summary>Creates an identity for a provider account that nobody has used before.</summary>
public record RegisterIdentity(IdentityId Identity, string DisplayName, ProviderAccount Account)
{
    public Guid Binding => Account.Key;
}

/// <summary>Links another provider account to an existing identity. The caller has verified a session of each.</summary>
public record LinkProvider(IdentityId Identity, ProviderAccount Account)
{
    public Guid Binding => Account.Key;
}

/// <summary>Runs against the control plane's store, because identities belong to no tenant.</summary>
[MartenStore(typeof(IControlPlaneStore))]
public static class RegisterIdentityHandler
{
    public static IEnumerable<IMartenOp> Handle(RegisterIdentity command,
        [Entity(nameof(RegisterIdentity.Binding), Required = false)] ProviderBinding? binding, TimeProvider clock)
    {
        var name = DisplayName.Validate(command.DisplayName, "Your name");
        if (ProviderBinding.Decide(binding, command.Account, command.Identity, clock.GetUtcNow()) is not { } created) yield break;
        yield return MartenOps.Insert(new IdentityAccount(command.Identity.Value, name));
        yield return MartenOps.Insert(created);
    }
}

/// <summary>Runs against the control plane's store, because identities belong to no tenant.</summary>
[MartenStore(typeof(IControlPlaneStore))]
public static class LinkProviderHandler
{
    public static IMartenOp Handle(LinkProvider command,
        [Entity(nameof(LinkProvider.Identity), OnMissing = OnMissing.ThrowException)] IdentityAccount account,
        [Entity(nameof(LinkProvider.Binding), Required = false)] ProviderBinding? binding, TimeProvider clock) =>
        ProviderBinding.Decide(binding, command.Account, account.Identity, clock.GetUtcNow()) is { } created
            ? MartenOps.Insert(created)
            : MartenOps.Nothing();
}
