using System;
using System.Linq;
using System.Security.Claims;
using Deydotci.Platform.Shared;
using Xunit;

namespace Deydotci.Platform.Web;

public class SessionCookieTests
{
    private static readonly DateTimeOffset At = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);

    [Fact]
    public void ASessionKeepsOneSignInForEachProviderOfTheSameIdentity()
    {
        var ada = IdentityId.New();
        var session = SessionCookie.Principal(new ClaimsPrincipal(), ada, new("harbour", At));
        session = SessionCookie.Principal(session, ada, new("meridian", null));
        session = SessionCookie.Principal(session, ada, new("harbour", At.AddHours(1)));

        Assert.Equal(ada, SessionCookie.IdentityOf(session));
        Assert.Equal([new("meridian", null), new("harbour", At.AddHours(1))], SessionCookie.AuthenticationsOf(session));
    }

    [Fact]
    public void AnotherIdentityStartsWithoutTheEarlierSignIns()
    {
        var session = SessionCookie.Principal(new ClaimsPrincipal(), IdentityId.New(), new("harbour", At));
        session = SessionCookie.Principal(session, IdentityId.New(), new("meridian", At));
        Assert.Equal(["meridian"], SessionCookie.AuthenticationsOf(session).Select(sign => sign.Provider));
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
