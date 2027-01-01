using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Caching.Memory;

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
/// only when the answer has changed. It starts with a read and needs nothing that only another copy of this host has, so
/// a browser can reconnect to any copy. Hyper ends the stream when the session is over.
/// </summary>
/// <remarks>
/// A stream ends in the last seconds of its access token. The browser then connects again, which renews the token and
/// stores the new cookie. That is also when a grant that ran out by its date disappears, because no event marks that moment.
/// </remarks>
internal sealed class LiveStream(Changes changes, ViewerReads reads, IHostApplicationLifetime host, TimeProvider clock)
{
    /// <summary>A viewer reads at most once in this time, however often the data changes.</summary>
    private static readonly TimeSpan Pace = TimeSpan.FromSeconds(1);

    /// <summary>An idle stream repeats its last ID this often, so that no proxy closes it.</summary>
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan Remembered = TimeSpan.FromMinutes(6);

    /// <summary>Stands for the answer on a page that shows none completely.</summary>
    private const string Unknown = "new";

    /// <summary>
    /// The latest answers by their fingerprints. A stream that starts again on this copy can then send only the difference,
    /// for example after the viewer saved a form. On another copy, the page gets the whole content.
    /// </summary>
    private readonly MemoryCache answers = new(new MemoryCacheOptions { SizeLimit = 1000 });

    private static readonly TimeSpan LastSeconds = TimeSpan.FromSeconds(28), ShortestLife = TimeSpan.FromSeconds(5);

    /// <param name="http">The request of the stream.</param>
    /// <param name="signals">What the browser sent. They say which answer the page shows.</param>
    /// <param name="page">The page that the stream keeps current.</param>
    /// <param name="read">Reads from the API as the viewer.</param>
    /// <param name="show">
    /// Turns an answer that the page doesn't show yet into patches. It also gets the answer that the page shows now, if this
    /// copy of the host still has it.
    /// </param>
    public IResult Follow<TAnswer>(HttpContext http, Signals signals, LivePage page, Func<CancellationToken, Task<TAnswer>> read,
        Func<TAnswer?, TAnswer, IEnumerable<LivePart>> show) where TAnswer : class =>
        Patch.Stream(request => FollowAsync(http, page, request.LastEventId ?? signals.Get(LiveRegion.Shown), read, show, request.Aborted));

    private async IAsyncEnumerable<Patch> FollowAsync<TAnswer>(HttpContext http, LivePage page, string? shown, Func<CancellationToken, Task<TAnswer>> read,
        Func<TAnswer?, TAnswer, IEnumerable<LivePart>> show, [EnumeratorCancellation] CancellationToken aborted) where TAnswer : class
    {
        if (!LiveAddress.IsFromThisBuild(http.Request))
        {
            yield return Patch.End(LiveRegion.NewRelease(page.Address));
            yield break;
        }

        // The first event sends the response's headers, which carry a renewed cookie. A browser that doesn't say
        // what its page shows gets the whole first answer.
        if (string.IsNullOrEmpty(shown)) shown = Unknown;
        yield return Patch.None.WithId(shown);
        var before = answers.Get(shown) as TAnswer;
        using var viewer = changes.Watch(page.Organisation, page.Areas, page.Resources);
        using var end = CancellationTokenSource.CreateLinkedTokenSource(aborted, host.ApplicationStopping);
        end.CancelAfter(LifeOf(await http.GetTokenAsync("expires_at"), clock.GetUtcNow(), Random.Shared.NextDouble()));
        while (!end.IsCancellationRequested)
        {
            var pace = Task.Delay(Pace, CancellationToken.None);
            var (answer, refusal) = await reads.ReadAsync(read, end.Token);
            if (refusal is not null)
            {
                yield return Patch.End(LiveRegion.Refused(refusal, page.Address));
                yield break;
            }
            // While the API doesn't answer, the page keeps what it shows, and this viewer tries again.
            if (answer is null) viewer.Mark();
            else
            {
                if (Fingerprint.Of(answer) is var current && current != shown)
                {
                    shown = current;
                    Patch[] patches = [.. LivePatches.Packed(show(before, answer))];
                    // Until the last patch has arrived, the page shows neither answer.
                    foreach (var patch in patches[..^1]) yield return Showing(patch, Unknown);
                    yield return Showing(patches[^1], shown);
                }
                before = answers.Set(shown, answer, new MemoryCacheEntryOptions { Size = 1, SlidingExpiration = Remembered });
            }
            await pace;
            while (await NextAsync(viewer, end.Token) is false) yield return Patch.None.WithId(shown);
        }
    }

    /// <summary>A reconnect sends the ID, and a new request for the stream sends the signal.</summary>
    private static Patch Showing(Patch patch, string shown) => (patch + Patch.Signals(LiveRegion.Shown, shown)).WithId(shown);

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
