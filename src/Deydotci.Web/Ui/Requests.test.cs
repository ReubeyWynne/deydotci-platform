using Hyper;
using Xunit;

namespace Deydotci.Web.Ui;

[Verifies(typeof(Requests))]
public class RequestsTests
{
    private sealed record Route(string Method, string Url) : IRoute;

    [Fact]
    public void AFormThatChangesSomethingIsNeverSentTwiceByTheBrowser()
    {
        var write = Requests.SendForm(new Route("POST", "/orgs/1/workers")).Code;
        Assert.StartsWith("@post('/orgs/1/workers', ", write);
        Assert.Contains("contentType: 'form'", write);
        // The first stops a repeat after an error status, and the second after a network error.
        Assert.Contains("retry: 'never'", write);
        Assert.Contains("retryMaxCount: 0", write);
        Assert.DoesNotContain("retry", Requests.SendForm(new Route("GET", "/orgs/1/workers")).Code);
    }
}
