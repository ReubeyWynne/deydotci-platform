using Deydotci.Identity.SignIn;
using Microsoft.EntityFrameworkCore;

namespace Deydotci.Identity.Accounts;

public sealed class AccountStore(IdentityDatabase database, TimeProvider clock)
{
    public async Task<Account?> FindAsync(Guid? id, CancellationToken cancellation) =>
        id is null ? null : await database.Accounts.AsNoTracking().SingleOrDefaultAsync(account => account.Id == id, cancellation);

    public async Task<ProviderBinding?> BindingAsync(ProviderAccount provider, CancellationToken cancellation) =>
        await database.Bindings.AsNoTracking().SingleOrDefaultAsync(binding => binding.Id == provider.Key, cancellation);

    /// <summary>The keys of the providers that are linked to the account.</summary>
    public async Task<string[]> LinkedAsync(Guid account, CancellationToken cancellation) =>
        await database.Bindings.Where(binding => binding.AccountId == account).Select(binding => binding.Provider).Distinct().Order().ToArrayAsync(cancellation);

    public async Task<Account[]> AllAsync(CancellationToken cancellation) =>
        await database.Accounts.AsNoTracking().OrderBy(account => account.DisplayName).ToArrayAsync(cancellation);

    /// <summary>
    /// Creates an account, and returns its ID. A second submission for the same provider account finds the one that the
    /// first created, even when both run at once. Only the development sign-in has no provider account.
    /// </summary>
    public async Task<Guid> RegisterAsync(string name, ProviderAccount? provider, CancellationToken cancellation)
    {
        var account = new Account(Guid.CreateVersion7(), AccountRules.Name(name));
        if (provider is not null && await BindingAsync(provider, cancellation) is { } existing) return existing.AccountId;
        database.Accounts.Add(account);
        if (provider is not null) database.Bindings.Add(AccountRules.Bind(provider, account.Id, clock.GetUtcNow()));
        try
        {
            await database.SaveChangesAsync(cancellation);
            return account.Id;
        }
        catch (DbUpdateException) when (provider is not null)
        {
            database.ChangeTracker.Clear();
            return (await BindingAsync(provider, cancellation) ?? throw new InvalidOperationException("The account couldn't be saved.")).AccountId;
        }
    }

    public async Task LinkAsync(Guid account, ProviderAccount provider, IEnumerable<CompletedSignIn> session, CancellationToken cancellation)
    {
        if (AccountRules.Link(await BindingAsync(provider, cancellation), provider, account, session, clock.GetUtcNow()) is not { } created) return;
        database.Bindings.Add(created);
        try
        {
            await database.SaveChangesAsync(cancellation);
        }
        catch (DbUpdateException)
        {
            // Somebody bound the same provider account first. The rule decides again with their binding.
            database.ChangeTracker.Clear();
            var winner = await BindingAsync(provider, cancellation) ?? throw new InvalidOperationException("The link couldn't be saved.");
            AccountRules.Link(winner, provider, account, session, clock.GetUtcNow());
        }
    }
}
