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
}
