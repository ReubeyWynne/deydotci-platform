using Xunit;

namespace Deydotci.Web.SignIn;

public class StartSignInTests
{
    [Theory]
    [Verifies(typeof(StartSignIn), nameof(StartSignIn.LocalPath))]
    [InlineData("/orgs/1?page=2", "/orgs/1?page=2")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("/\t/evil.example", "/")]
    [InlineData("https://evil.example", "/")]
    [InlineData("", "/")]
    [InlineData(null, "/")]
    public void OnlyALocalPathCanBeAReturnAddress(string? path, string expected) => Assert.Equal(expected, StartSignIn.LocalPath(path));
}
