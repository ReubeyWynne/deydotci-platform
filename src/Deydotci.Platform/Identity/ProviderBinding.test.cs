using System;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Identity;

[Verifies(typeof(ProviderAccount))]
public class ProviderBindingTests
{
    private static readonly ProviderAccount Account = new("harbour", "https://harbour.example", "42");

    [Fact]
    public void AnAccountLinksToOneIdentityOnly()
    {
        var ada = IdentityId.New();
        var binding = ProviderBinding.Decide(null, Account, ada, DateTimeOffset.UnixEpoch)!;
        Assert.Equal((Account.Key, ada), (binding.Id, binding.Identity));
        Assert.Null(ProviderBinding.Decide(binding, Account, ada, DateTimeOffset.UnixEpoch));
        Assert.Throws<InvalidCommandException>(() => ProviderBinding.Decide(binding, Account, IdentityId.New(), DateTimeOffset.UnixEpoch));
    }

    [Theory]
    [InlineData("harbour", 1, true)]
    [InlineData("harbour", 11, false)]
    [InlineData("harbour", null, false)]
    [InlineData(SessionAuthentication.Development, 1, false)]
    public void ALinkNeedsARecentSignInOfTheIdentityItself(string provider, int? minutesAgo, bool allowed)
    {
        var (ada, now) = (IdentityId.New(), DateTimeOffset.UnixEpoch.AddDays(1));
        SessionAuthentication[] session = [new(provider, minutesAgo is { } minutes ? now.AddMinutes(-minutes) : null)];
        if (allowed) Assert.Equal(ada, ProviderBinding.DecideLink(null, Account, ada, session, now)!.Identity);
        else Assert.Throws<AccessDeniedException>(() => ProviderBinding.DecideLink(null, Account, ada, session, now));
    }

    [Fact]
    public void TheIssuerAndTheSubjectMakeTheKey()
    {
        Assert.Equal(Account.Key, (Account with { Provider = "renamed" }).Key);
        Assert.NotEqual(Account.Key, (Account with { Issuer = "https://meridian.example" }).Key);
        Assert.NotEqual(Account.Key, (Account with { Subject = "43" }).Key);
        // Moving a character from the subject to the issuer must not produce the same key.
        Assert.NotEqual(new ProviderAccount("a", "https://a", "bc").Key, new ProviderAccount("a", "https://ab", "c").Key);
    }
}
