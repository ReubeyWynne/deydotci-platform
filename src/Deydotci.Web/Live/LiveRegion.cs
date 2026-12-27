using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Live;

/// <summary>
/// The part of a page that needs the viewer's access, with the stream that keeps it current. Without script, the content
/// works as before.
/// </summary>
internal static class LiveRegion
{
    private const string Region = "live-region", Status = "live-status", Saved = "saved";

    /// <param name="stream">The endpoint that keeps the content current.</param>
    /// <param name="children">The content.</param>
    public static Widget Of(IRoute stream, IReadOnlyList<Widget?> children) =>
        Container(key: Region, child: Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children: [Opener(stream), .. children]));

    /// <summary>
    /// The element that owns the stream. A patch with another stream closes the old one and opens the new one, for example
    /// when a search changes what the page shows. A form that was saved on this page also starts the stream again. It then
    /// reads at once, so the person sees their own change without waiting for a signal.
    /// </summary>
    public static Widget Opener(IRoute stream)
    {
        var open = Listen(new LiveAddress(stream), SignalFilter.None, reopen: true);
        return StatusLine().Init(open).On(Saved, open, EventModifiers.Window);
    }

    /// <summary>Tells the page that a form on it was saved.</summary>
    public static Patch ReadAgain() => Patch.Script($"window.dispatchEvent(new Event('{Saved}'))");

    /// <summary>
    /// Replaces only the line about the page itself. The rest stays, because it may hold a form that the person is
    /// filling in.
    /// </summary>
    public static Patch SessionEnded(IRoute page) =>
        Patch.Widgets(StatusLine("Your session has ended, so this page no longer updates.", Go(new ChooseSignIn(page.Url), "Sign in again")));

    /// <inheritdoc cref="SessionEnded"/>
    public static Patch NewRelease(IRoute page) =>
        Patch.Widgets(StatusLine("This page has a new version. Reload it to see updates again.", Go(page, "Reload the page")));

    /// <summary>Replaces all of the content, because the viewer lost access to it.</summary>
    public static Patch Refused(Refusal refusal, IRoute page) =>
        Patch.Widgets(Container(key: Region, child: RefusalPages.Section(refusal, page)).AsStatus());

    /// <summary>It takes no space while it is empty.</summary>
    private static Widget StatusLine(string? message = null, Widget? action = null) =>
        Column(key: Status, crossAxisAlignment: CrossAxisAlignment.Start, spacing: 4, children: message is null ? [] : [Text(message), action])
            .Styled(Shell.Notice).Class(message is null ? "warning empty" : "warning").AsStatus();
}

/// <summary>The address of a stream, with the build that drew the page.</summary>
internal sealed record LiveAddress(IRoute Stream) : IRoute
{
    private const string BuildKey = "build";

    /// <summary>A stream from another build could send markup that an open page doesn't expect.</summary>
    private static readonly string Build = typeof(LiveAddress).Module.ModuleVersionId.ToString("N")[..8];

    public string Method => Stream.Method;

    public string Url => $"{Stream.Url}{(Stream.Url.Contains('?') ? '&' : '?')}{BuildKey}={Build}";

    public static bool IsFromThisBuild(HttpRequest request) => request.Query[BuildKey] == Build;
}
