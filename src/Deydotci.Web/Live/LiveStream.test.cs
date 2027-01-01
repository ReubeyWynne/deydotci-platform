using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Deydotci.Web.Live;

[Verifies(typeof(LiveStream)), Verifies(typeof(Changes))]
public class LiveStreamTests
{
    [Fact]
    public void AStreamEndsWhileTheNextRequestStillRenewsTheToken()
    {
        var now = new DateTimeOffset(2026, 1, 5, 9, 0, 0, TimeSpan.Zero);
        TimeSpan Life(TimeSpan token, double random) => LiveStream.LifeOf((now + token).ToString("o", CultureInfo.InvariantCulture), now, random);

        // A session renews its token in the last 30 seconds.
        Assert.Equal(TimeSpan.FromSeconds(300), Life(TimeSpan.FromMinutes(5), 0));
        Assert.Equal(TimeSpan.FromSeconds(272), Life(TimeSpan.FromMinutes(5), 1));
        // A token that has run out, or none, still gives a short stream instead of a loop of requests.
        Assert.Equal(TimeSpan.FromSeconds(5), Life(TimeSpan.FromMinutes(-1), 0.5));
        Assert.Equal(TimeSpan.FromSeconds(5), LiveStream.LifeOf(null, now, 0.5));
    }

    [Fact]
    public async Task ManySignalsDuringAReadCostOneMoreRead()
    {
        var changes = new Changes(null!, null!, null!);
        using var viewer = changes.Watch("0f", [Areas.Access]);
        for (var i = 0; i < 1000; i++) viewer.Mark();
        Assert.True(await viewer.MarkedAsync(TestContext.Current.CancellationToken));
        using var soon = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await viewer.MarkedAsync(soon.Token));
    }

    [Fact]
    public void AClosedPageIsForgotten()
    {
        var changes = new Changes(null!, null!, null!);
        var viewer = changes.Watch("0f", [Areas.Access]);
        Assert.Equal(1, changes.Count);
        viewer.Dispose();
        Assert.Equal(0, changes.Count);
    }

    [Theory]
    // A copy of the API from before resources names whole areas, and every watcher hears of them.
    [InlineData("Workforce", null, true)]
    [InlineData("Workforce", "a1", true)]
    [InlineData("Access", "a1", false)]
    // A change with resources reaches a watcher of the area, and a watcher of one of the resources.
    [InlineData("Workforce,Workforce:a1|b2", null, true)]
    [InlineData("Workforce,Workforce:a1|b2", "B2", true)]
    [InlineData("Workforce,Workforce:a1|b2", "c3", false)]
    // A change of another area of the same organisation is no reason to read.
    [InlineData("Access,Access:a1", "a1", false)]
    // A watcher of resources hears of a change to the whole area, which names none of them.
    [InlineData("Workforce,Workforce:a1,Access", "c3", false)]
    public void AViewerHearsOfItsAreaAndOfItsResources(string signal, string? watched, bool marked)
    {
        var changes = new Changes(null!, null!, null!);
        using var viewer = changes.Watch("0f", [Areas.Workforce], watched is null ? null : [watched]);
        Assert.Equal(marked, viewer.Concerns(Words.Read(signal)));
    }
}
