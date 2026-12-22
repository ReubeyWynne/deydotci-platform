using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Deydotci.Identity.Accounts;

/// <summary>One person, whichever providers they use. It holds no permissions, memberships or employee data.</summary>
public sealed record Account(Guid Id, string DisplayName);

/// <summary>An account at a trusted issuer. The pair of issuer and subject identifies it, and an email address never does.</summary>
public sealed record ProviderAccount(string Provider, string Issuer, string Subject)
{
    /// <summary>A stable key for the pair. The issuer's length keeps two different pairs from joining into the same text.</summary>
    public Guid Key => new(SHA256.HashData(Encoding.UTF8.GetBytes($"{Issuer.Length}:{Issuer}{Subject}")).AsSpan(..16));
}

/// <summary>
/// The verified link from one provider account to one person. The provider account is its key, so of two people who claim
/// one at the same time, only one insert succeeds.
/// </summary>
public sealed record ProviderBinding(Guid Id, Guid AccountId, string Provider, string Issuer, string Subject, DateTimeOffset VerifiedAt);

/// <summary>
/// The accounts, their providers, OpenIddict's clients and tokens, and the encrypted keys of this host's cookies. No other host reads this database.
/// </summary>
public sealed class IdentityDatabase(DbContextOptions<IdentityDatabase> options) : DbContext(options), IDataProtectionKeyContext
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<ProviderBinding> Bindings => Set<ProviderBinding>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Account>().Property(account => account.DisplayName).HasMaxLength(AccountRules.LongestName);
        model.Entity<ProviderBinding>().HasOne<Account>().WithMany().HasForeignKey(binding => binding.AccountId);
    }
}
