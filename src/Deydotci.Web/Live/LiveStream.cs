using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;
using Microsoft.AspNetCore.Authentication;

namespace Deydotci.Web.Live;

/// <summary>What a live page shows now. <paramref name="Version"/> changes whenever the patch would.</summary>
internal sealed record LiveView(string Version, Patch Patch);

/// <summary>What a live page tells its stream: where it is, which release drew it, and the version that it shows.</summary>
internal sealed record LivePage(string Organisation, IReadOnlyCollection<string> Areas, string Release, string Version, IRoute Page);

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
internal sealed class LiveStream(Changes changes, IHostApplicationLifetime host, TimeProvider clock, ILogger<LiveStream> log)
{
    private const string Region = "live-region", Status = "live-status";

    /// <summary>
    /// The ID of the last event of a stream that is over. Datastar opens a stream again even after a patch has removed its
    /// element, if the stream ends in the same moment. It then states this ID, and only an answer without content stops it.
    /// </summary>
    private const string Over = "over";

    /// <summary>A viewer reads at most once in this time, however often the data changes.</summary>
    private static readonly TimeSpan Pace = TimeSpan.FromSeconds(1);

    /// <summary>An idle stream repeats its last ID this often, so that no proxy closes it.</summary>
    private static readonly TimeSpan Idle = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan LastSeconds = TimeSpan.FromSeconds(28), ShortestLife = TimeSpan.FromSeconds(5), LongestRead = TimeSpan.FromSeconds(10);

    /// <summary>Identifies the build of the pages. A stream from another build could send markup that an open page doesn't expect.</summary>
    public static string Release { get; } = typeof(LiveStream).Module.ModuleVersionId.ToString("N")[..8];

    // One change can make every viewer of an organisation read at once. A low limit keeps those reads from delaying the
    // pages that people open meanwhile. ADR 013 has the measurements.
    private readonly SemaphoreSlim reads = new(4);

    public static string VersionOf(ReadOnlySpan<byte> content) => Convert.ToHexStringLower(SHA256.HashData(content))[..16];

    /// <summary>
    /// The part of a page that needs the person's access, with the stream that keeps it current. Losing access replaces all
    /// of it. Without script the content works as before.
    /// </summary>
    public static Widget Content(IRoute stream, IReadOnlyList<Widget?> children) =>
        Column(key: Region, crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children: [
            Opener(stream),
            .. children,
        ]);

    /// <summary>The element that owns the page's stream. A patch with another stream closes the old one and opens the new one.</summary>
    public static Widget Opener(IRoute stream) => Notice(Status).Init(KeepOpen(stream));

    /// <summary>A line that a patch can fill. It takes no space while it is empty.</summary>
    public static Widget Notice(string key, string? message = null, Widget? action = null) =>
        Column(key: key, crossAxisAlignment: CrossAxisAlignment.Start, spacing: 4, children: message is null ? [] : [Text(message), action])
            .Class("notice").Attr("role", "status");

    /// <summary>
    /// Opens the stream again after every end, and closes it with its element. The next release of HyperWidgets does this
    /// with <c>keepOpen: true</c>, which should then replace this method.
    /// </summary>
    private static Expr KeepOpen(IRoute stream)
    {
        const string close = "requestCancellation: 'cleanup'";
        var once = Send(stream, closeWhenRemoved: true).Code;
        return once.Contains(close) ? new(once.Replace(close, close + ", retry: 'always', retryMaxCount: Infinity, retryInterval: 500 + Math.random() * 1000"))
            : throw new InvalidOperationException("Hyper writes streams in another way now. Use its keepOpen option.");
    }

    public IResult Follow(HttpContext http, LivePage page, Func<CancellationToken, Task<LiveView>> read) =>
        http.Request.Headers["Last-Event-ID"] == Over ? Results.NoContent()
            : Patch.Stream(request => FollowAsync(http, page, request.LastEventId ?? page.Version, read, request.Aborted));

    private async IAsyncEnumerable<Patch> FollowAsync(HttpContext http, LivePage page, string shown, Func<CancellationToken, Task<LiveView>> read,
        [EnumeratorCancellation] CancellationToken aborted)
    {
        // These two replace only the line for the state of the page. The rest stays, because it may hold a form that the
        // person is filling in.
        if (http.User.Identity?.IsAuthenticated != true)
        {
            yield return Patch.Widgets(Notice(Status, "Your session has ended, so this page no longer updates.", Shell.Go(new ChooseSignIn(page.Page.Url), "Sign in again"))).WithId(Over);
            yield break;
        }
        if (page.Release != Release)
        {
            yield return Patch.Widgets(Notice(Status, "This page has a new version. Reload it to see updates again.", Shell.Go(page.Page, "Reload the page"))).WithId(Over);
            yield break;
        }

        // The first event sends the response's headers, which carry a renewed cookie.
        yield return Patch.None.WithId(shown);
        using var viewer = changes.Watch(page.Organisation, page.Areas);
        using var end = CancellationTokenSource.CreateLinkedTokenSource(aborted, host.ApplicationStopping);
        end.CancelAfter(LifeOf(await http.GetTokenAsync("expires_at"), clock.GetUtcNow(), Random.Shared.NextDouble()));
        while (!end.IsCancellationRequested)
        {
            var pace = Task.Delay(Pace, CancellationToken.None);
            var (view, refusal) = await ReadAsync(read, end.Token);
            if (refusal is not null)
            {
                yield return Patch.Widgets(Column(key: Region, crossAxisAlignment: CrossAxisAlignment.Stretch, children: [RefusalPages.Section(refusal, page.Page)]).Attr("role", "status")).WithId(Over);
                yield break;
            }
            // While the API doesn't answer, the page keeps what it shows, and this viewer tries again.
            if (view is null) viewer.Mark();
            else if (view.Version != shown)
            {
                shown = view.Version;
                yield return view.Patch.WithId(shown);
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

    /// <summary>The view, or the reason why the person may not see it, or neither when nobody could say.</summary>
    private async Task<(LiveView? View, Refusal? Refusal)> ReadAsync(Func<CancellationToken, Task<LiveView>> read, CancellationToken end)
    {
        try
        {
            await reads.WaitAsync(end);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(end);
            limit.CancelAfter(LongestRead);
            try { return (await read(limit.Token), null); }
            finally { reads.Release(); }
        }
        // The session was valid when the stream started, so a 401 means that its token ran out while nobody could renew it.
        catch (RefusedException ex) when (ex.Refusal.Status is >= 400 and < 500 and not (StatusCodes.Status401Unauthorized or StatusCodes.Status408RequestTimeout or StatusCodes.Status429TooManyRequests))
        {
            return (null, ex.Refusal);
        }
        catch (Exception ex) when (ex is RefusedException or HttpRequestException or IOException or OperationCanceledException)
        {
            if (!end.IsCancellationRequested) log.LogWarning(ex, "A live page couldn't read from the API.");
            return default;
        }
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
