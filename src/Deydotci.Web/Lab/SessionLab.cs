using System.Runtime.CompilerServices;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;

namespace Deydotci.Web.Lab;

/// <summary>
/// A signed-in page with one command, one live stream and one form, for checking what Hyper does when a session ends. Only a
/// development host maps it. Its endpoints carry <c>[Authorize]</c>, and Hyper answers for them once the session is over.
/// <see cref="KeepDraft"/> stores the unsaved note in the browser.
/// </summary>
[Route("GET /lab/session", Group = Group)]
public sealed partial record ShowSessionLab(bool KeepDraft = false)
{
    internal const string Group = "lab";

    [Authorize]
    public static Page Handle(ShowSessionLab route) => new SessionLabPage(route);
}

/// <summary>Ends the session after a few seconds. The browser keeps the cookie, and this host then refuses it, as after a real expiry.</summary>
[Route("POST /lab/session/end", Group = ShowSessionLab.Group)]
public sealed partial record EndLabSession(int Seconds = 4, bool KeepDraft = false)
{
    [Authorize]
    public static async Task<IResult> Handle(EndLabSession route, HttpContext http)
    {
        var session = await http.AuthenticateAsync();
        session.Properties!.IssuedUtc = DateTimeOffset.UtcNow;
        session.Properties.ExpiresUtc = DateTimeOffset.UtcNow.AddSeconds(route.Seconds);
        // Otherwise each request in the second half of the session would extend it.
        session.Properties.AllowRefresh = false;
        await http.SignInAsync(session.Principal!, session.Properties);
        return Results.Redirect(new ShowSessionLab(route.KeepDraft).Url);
    }
}

[Route("POST /lab/session/note", Group = ShowSessionLab.Group)]
public sealed partial record SaveLabNote
{
    [Authorize]
    public static Patch Handle(SaveLabNote route, Signals signals) => SessionLabPage.Saved(signals);
}

[Route("GET /lab/session/live", Group = ShowSessionLab.Group)]
public sealed partial record WatchLab
{
    [Authorize, SessionStream]
    public static IResult Handle(WatchLab route) => Patch.Stream(request => SessionLabPage.Ticks(request.Aborted));
}

/// <summary>
/// Leads a command of an ended session to the sign-in, and asks first when that would discard an unsaved note. Hyper ends the
/// streams by itself and shows a link, because a redirect that the person didn't ask for would discard what they are typing.
/// </summary>
internal sealed class LabChallenges(SessionStreamChallenge streams) : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler ordinary = new();

    public static string SignIn(string returnTo) => new ChooseSignIn(returnTo).Url;

    public async Task HandleAsync(RequestDelegate next, HttpContext http, AuthorizationPolicy policy, PolicyAuthorizationResult result)
    {
        if (await streams.TryHandleAsync(http, result)) return;
        if (await DatastarChallenge.TryRedirectAsync(http, result, SignIn, SessionLabPage.Unsaved, "Your session has ended. Signing in again discards your unsaved note.")) return;
        await ordinary.HandleAsync(next, http, policy, result);
    }
}

internal static class SessionLab
{
    public static void AddSessionLab(this IServiceCollection services)
    {
        services.AddSessionStreams(options => options.SignInUrl = LabChallenges.SignIn);
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, LabChallenges>();
    }
}

public sealed partial record SessionLabPage(ShowSessionLab Shown) : Page
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);
    private static readonly Signal<string> Note = new("note"), Draft = new("_labDraft");

    /// <summary>Whether leaving the page would lose something. A note that the browser stores is safe.</summary>
    internal static readonly Signal<bool> Unsaved = new("_labUnsaved");

    public override string Title => "Session lab · deydotci";

    protected override Widget Scaffold() => Shell.Content([
        Shell.Section("Live stream", [
            // The element that opens the stream stays outside the patches, because replacing it would close the stream.
            Column(key: "lab-live", children: [Tick(0)]).Init(Listen(new WatchLab())),
        ]),
        Shell.Section("Command", [Shown.KeepDraft ? DraftForm() : NoteForm(), Result("Nothing saved")]),
        Shell.Section("End the session", [
            Forms.Post(new EndLabSession(4, Shown.KeepDraft), "End the session", [Forms.Submit("End it in 4 seconds")], enhance: false),
        ]),
    ]);

    private static Expr Save => Call(new SaveLabNote(), SignalFilter.Only(Note));

    private static Widget NoteForm() => Form([Field("Note", TextField(Note), key: "note"), SubmitButton("Save note")], onSubmit: Save)
        .On(Events.Input, _ => Unsaved.Value = true)
        .Signals(Note, "")
        .Signals(Unsaved, false);

    /// <summary>Only a signal that stays in the browser can be stored there, so the form copies it into the one that it sends.</summary>
    private static Widget DraftForm() => Form([Field("Note", TextField(Draft), key: "note").Init(() => Note.Value = Draft.Value), SubmitButton("Save note")], onSubmit: Save)
        .On(Events.Input, _ => Note.Value = Draft.Value)
        .Signals(Note, "")
        .Signals(Unsaved, false)
        .PersistedSignals(Draft, "", "lab.session.draft");

    public static Patch Saved(Signals signals) => Patch.Widgets(Result($"Saved: {signals.Get(Note)}")) + Patch.Signals(Unsaved, false);

    private static Widget Result(string text) => Container(key: "lab-result", child: Text(text));

    private static Widget Tick(int count) => Container(key: "lab-tick", child: Text($"Tick {count}"));

    /// <summary>Counts until the browser leaves or the session ends.</summary>
    public static async IAsyncEnumerable<Patch> Ticks([EnumeratorCancellation] CancellationToken cancellation)
    {
        for (var count = 1; ; count++)
        {
            yield return Patch.Widgets(Tick(count));
            await Task.Delay(Interval, cancellation);
        }
    }
}
