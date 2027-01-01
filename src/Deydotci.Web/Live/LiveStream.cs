using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Authentication;

namespace Deydotci.Web.Live;

/// <summary>The page that a stream belongs to, and the areas of its organisation that can change what it shows.</summary>
internal sealed record LivePage(string Organisation, IRoute Address, IReadOnlyCollection<string> Areas, IReadOnlyCollection<string>? Resources = null);

/// <summary>
/// Marks the endpoint of a live stream. A browser repeats these requests by itself, so they don't count as activity of
/// the person and don't keep an idle session open.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class LiveStreamAttribute : Attribute;

/// <summary>
/// Keeps the lists of an open page current. A stream reads through the API as the person who watches it, and sends a patch
/// only when the answer has changed. It starts with a read and holds nothing that another copy of this host would need, so
/// a browser can reconnect to any copy.
/// </summary>
/// <remarks>
/// A stream ends in the last seconds of its access token. The browser then connects again, which renews the token and
/// stores the new cookie. That is also when a grant that ran out by its date disappears, because no event marks that moment.
/// </remarks>
internal sealed class LiveStream(Changes changes, ViewerReads reads, IHostApplicationLifetime host, TimeProvider clock)
{
    /// <summary>
    /// The ID of the last event of a stream that is over. Datastar opens a stream again even after a patch has removed its
    /// element, if the stream ends in the same moment. It then states this ID, and only an answer without content stops it.
    /// </summary>
    private const string Over = "over";

    /// <summary>A viewer reads at most once in this time, however often the data changes.</summary>
    private static readonly TimeSpan Pace = TimeSpan.FromSeconds(1);

    /// <summary>An idle stream repeats its last ID this often, so that no proxy closes it.</summary>
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan LastSeconds = TimeSpan.FromSeconds(28), ShortestLife = TimeSpan.FromSeconds(5);

    /// <param name="http">The request of the stream.</param>
    /// <param name="page">The page that the stream keeps current.</param>
    /// <param name="read">Reads from the API as the viewer.</param>
    /// <param name="show">Turns an answer that the page doesn't show yet into a patch.</param>
    public IResult Follow<TAnswer>(HttpContext http, LivePage page, Func<CancellationToken, Task<TAnswer>> read, Func<TAnswer, Patch> show) where TAnswer : class =>
        http.Request.Headers["Last-Event-ID"] == Over ? Results.NoContent()
            : Patch.Stream(request => FollowAsync(http, page, request.LastEventId, read, show, request.Aborted));

    private async IAsyncEnumerable<Patch> FollowAsync<TAnswer>(HttpContext http, LivePage page, string? shown, Func<CancellationToken, Task<TAnswer>> read,
        Func<TAnswer, Patch> show, [EnumeratorCancellation] CancellationToken aborted) where TAnswer : class
    {
        if (http.User.Identity?.IsAuthenticated != true)
        {
            yield return LiveRegion.SessionEnded(page.Address).WithId(Over);
            yield break;
        }
        if (!LiveAddress.IsFromThisBuild(http.Request))
        {
            yield return LiveRegion.NewRelease(page.Address).WithId(Over);
            yield break;
        }

        // The first event sends the response's headers, which carry a renewed cookie. A browser that has just opened the page
        // states no ID, and then the first answer always becomes a patch.
        yield return Patch.None.WithId(shown ??= "new");
        using var viewer = changes.Watch(page.Organisation, page.Areas, page.Resources);
        using var end = CancellationTokenSource.CreateLinkedTokenSource(aborted, host.ApplicationStopping);
        end.CancelAfter(LifeOf(await http.GetTokenAsync("expires_at"), clock.GetUtcNow(), Random.Shared.NextDouble()));
        while (!end.IsCancellationRequested)
        {
            var pace = Task.Delay(Pace, CancellationToken.None);
            var (answer, refusal) = await reads.ReadAsync(read, end.Token);
            if (refusal is not null)
            {
                yield return LiveRegion.Refused(refusal, page.Address).WithId(Over);
                yield break;
            }
            // While the API doesn't answer, the page keeps what it shows, and this viewer tries again.
            if (answer is null) viewer.Mark();
            else if (Fingerprint.Of(answer) is var current && current != shown)
            {
                shown = current;
                yield return show(answer).WithId(shown);
            }
            await pace;
            while (await NextAsync(viewer, end.Token) is false) yield return Patch.None.WithId(shown);
        }
    }

    /// <summary>True when the viewer should read, false when nothing happened for a while, and null at the end of the stream.</summary>
    private static async Task<bool?> NextAsync(Changes.Viewer viewer, CancellationToken end)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(end);
        idle.CancelAfter(Idle);
        try { return await viewer.MarkedAsync(idle.Token); }
        catch (OperationCanceledException) { return end.IsCancellationRequested ? null : false; }
    }

    /// <summary>
    /// Until a random moment in the last seconds of the access token, so that streams which began together don't all
    /// reconnect together. While the identity host is down, the old token can already have run out.
    /// </summary>
    internal static TimeSpan LifeOf(string? expiresAt, DateTimeOffset now, double random)
    {
        var life = DateTimeOffset.TryParse(expiresAt, CultureInfo.InvariantCulture, out var expires) ? expires - now - LastSeconds * random : TimeSpan.Zero;
        return life > ShortestLife ? life : ShortestLife;
    }
}
