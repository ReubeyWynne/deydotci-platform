using System;
using System.Linq;
using System.Security.Claims;
using Xunit;

namespace Deydotci.Identity.SignIn;

[Verifies(typeof(CompletedSignIn))]
public class SessionTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    [Fact]
    public void ASessionKeepsOneSignInForEachProviderOfTheSameAccount()
    {
        var ada = Guid.NewGuid();
        var session = Session.With(new ClaimsPrincipal(), ada, new("harbour", At));
        session = Session.With(session, ada, new("meridian", null));
        session = Session.With(session, ada, new("harbour", At.AddHours(1)));

        Assert.Equal(ada, Session.AccountOf(session));
        Assert.Equal([new("meridian", null), new("harbour", At.AddHours(1))], Session.SignInsOf(session));
    }

    [Fact]
    public void AnotherAccountStartsWithoutTheEarlierSignIns()
    {
        var session = Session.With(new ClaimsPrincipal(), Guid.NewGuid(), new("harbour", At));
        session = Session.With(session, Guid.NewGuid(), new("meridian", At));
        Assert.Equal(["meridian"], Session.SignInsOf(session).Select(sign => sign.Provider));
    }

    [Theory]
    [Verifies(typeof(ProviderSignIn), nameof(ProviderSignIn.LocalPath))]
    [InlineData("/orgs/1?page=2", "/orgs/1?page=2")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/\t/evil.example", "/")]
    [InlineData("https://evil.example", "/")]
    [InlineData("", "/")]
    [InlineData(null, "/")]
    public void OnlyALocalPathCanBeAReturnAddress(string? path, string expected) => Assert.Equal(expected, ProviderSignIn.LocalPath(path));
}
