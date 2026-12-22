using System;
using Deydotci.Identity.SignIn;
using Xunit;

namespace Deydotci.Identity.Accounts;

[Verifies(typeof(ProviderAccount)), Verifies(typeof(StepUp), nameof(StepUp.Find))]
public class AccountRulesTests
{
    private static readonly ProviderAccount Harbour = new("harbour", "https://harbour.example", "42");
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch.AddDays(1);

    [Fact]
    public void AProviderAccountLinksToOneAccountOnly()
    {
        var ada = Guid.NewGuid();
        CompletedSignIn[] session = [new("meridian", Now)];
        var binding = AccountRules.Link(null, Harbour, ada, session, Now)!;
        Assert.Equal((Harbour.Key, ada), (binding.Id, binding.AccountId));
        Assert.Null(AccountRules.Link(binding, Harbour, ada, session, Now));
        Assert.Equal(409, Assert.Throws<RefusedException>(() => AccountRules.Link(binding, Harbour, Guid.NewGuid(), session, Now)).Status);
    }

    [Theory]
    [InlineData("harbour", 1, true)]
    [InlineData("harbour", 11, false)]
    [InlineData("harbour", null, false)]
    [InlineData(CompletedSignIn.Development, 1, false)]
    public void ALinkNeedsARecentSignInOfThePersonThemselves(string provider, int? minutesAgo, bool allowed)
    {
        CompletedSignIn[] session = [new(provider, minutesAgo is { } minutes ? Now.AddMinutes(-minutes) : null)];
        if (allowed) Assert.NotNull(AccountRules.Link(null, Harbour, Guid.NewGuid(), session, Now));
        else Assert.Equal(403, Assert.Throws<RefusedException>(() => AccountRules.Link(null, Harbour, Guid.NewGuid(), session, Now)).Status);
    }

    [Fact]
    public void ANameHasOneToEightyCharacters()
    {
        Assert.Equal("Ada", AccountRules.Name(" Ada "));
        foreach (var bad in new[] { null, "", "   ", new string('a', AccountRules.LongestName + 1) })
            Assert.Equal(400, Assert.Throws<RefusedException>(() => AccountRules.Name(bad)).Status);
    }

    [Fact]
    public void TheIssuerAndTheSubjectMakeTheKey()
    {
        Assert.Equal(Harbour.Key, (Harbour with { Provider = "renamed" }).Key);
        Assert.NotEqual(Harbour.Key, (Harbour with { Issuer = "https://meridian.example" }).Key);
        Assert.NotEqual(Harbour.Key, (Harbour with { Subject = "43" }).Key);
        // Moving a character from the subject to the issuer must not produce the same key.
        Assert.NotEqual(new ProviderAccount("a", "https://a", "bc").Key, new ProviderAccount("a", "https://ab", "c").Key);
    }
}
