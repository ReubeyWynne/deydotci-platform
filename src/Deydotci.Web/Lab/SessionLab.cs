using System.Runtime.CompilerServices;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace Deydotci.Web.Lab;

/// <summary>
/// A signed-in page with one command, one live stream and one form, for checking what Hyper does when a session ends
/// (hyperwidgets issue 227). Only a development host maps it. With <see cref="Handled"/> off, the endpoints use
/// <c>[Authorize]</c> alone, as ASP.NET Core documents it. With it on, they answer an ended session with patches.
/// <see cref="KeepDraft"/> stores the unsaved note in the browser.
/// </summary>
[Route("GET /lab/session", Group = Group)]
public sealed partial record ShowSessionLab(bool Handled = false, bool KeepDraft = false)
{
    internal const string Group = "lab";

    [Authorize]
    public static Page Handle(ShowSessionLab route) => new SessionLabPage(route);
}

/// <summary>Ends the session after a few seconds. The browser keeps the cookie, and this host then refuses it, as after a real expiry.</summary>
[Route("POST /lab/session/end", Group = ShowSessionLab.Group)]
public sealed partial record EndLabSession(int Seconds = 4, bool Handled = false, bool KeepDraft = false)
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
        return Results.Redirect(new ShowSessionLab(route.Handled, route.KeepDraft).Url);
    }
}

[Route("POST /lab/session/note", Group = ShowSessionLab.Group)]
public sealed partial record SaveLabNote
{
    [Authorize]
    public static Patch Handle(SaveLabNote route, Signals signals) => SessionLabPage.Saved(signals);
}

[Route("POST /lab/session/note/handled", Group = ShowSessionLab.Group)]
public sealed partial record SaveLabNoteHandled(bool KeepDraft = false)
{
    public static Patch Handle(SaveLabNoteHandled route, Signals signals, HttpContext http) =>
        http.User.Identity?.IsAuthenticated == true ? SessionLabPage.Saved(signals)
            : Patch.Redirect(new ChooseSignIn(new ShowSessionLab(true, route.KeepDraft).Url));
}

[Route("GET /lab/session/live", Group = ShowSessionLab.Group)]
public sealed partial record WatchLab
{
    [Authorize]
    public static IAsyncEnumerable<Patch> Handle(WatchLab route, CancellationToken cancellation) => SessionLabPage.Ticks(null, cancellation);
}

[Route("GET /lab/session/live/handled", Group = ShowSessionLab.Group)]
public sealed partial record WatchLabHandled(bool KeepDraft = false)
{
    public static async IAsyncEnumerable<Patch> Handle(WatchLabHandled route, HttpContext http, [EnumeratorCancellation] CancellationToken cancellation)
    {
        var session = await http.AuthenticateAsync();
        if (session.Succeeded)
            await foreach (var patch in SessionLabPage.Ticks(session.Properties.ExpiresUtc, cancellation)) yield return patch;
        // The page stays, because a redirect that the person didn't ask for would discard what they are typing.
        yield return Patch.Widgets(SessionLabPage.Notice(new ShowSessionLab(true, route.KeepDraft)));
    }
}

public sealed partial record SessionLabPage(ShowSessionLab Shown) : Page
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);
    private static readonly Signal<string> Note = new("note"), Draft = new("_labDraft");

    public override string Title => "Session lab · deydotci";

    protected override Widget Scaffold() => Shell.Frame(null, [
        Shell.Section("Live stream", [
            // The element that opens the stream stays outside the patches, because replacing it would close the stream.
            Column(key: "lab-live", children: [Tick(0)])
                .Init(Shown.Handled ? Send(new WatchLabHandled(Shown.KeepDraft), closeWhenRemoved: true) : Send(new WatchLab(), closeWhenRemoved: true)),
            Notice(null),
        ]),
        Shell.Section("Command", [Shown.KeepDraft ? DraftForm() : NoteForm(), Result("Nothing saved")]),
        Shell.Section("End the session", [
            Forms.Post(new EndLabSession(4, Shown.Handled, Shown.KeepDraft), "End the session", [Forms.Submit("End it in 4 seconds")], enhance: false),
        ]),
    ]);

    private Expr Save => Shown.Handled ? Send(new SaveLabNoteHandled(Shown.KeepDraft)) : Send(new SaveLabNote());

    private Widget NoteForm() => Form([Field("Note", TextField(Note), key: "note"), SubmitButton("Save note")], onSubmit: Save).Signals(Note, "");

    /// <summary>Only a signal that stays in the browser can be stored there, so the form copies it into the one that it sends.</summary>
    private Widget DraftForm() => Form([Field("Note", TextField(Draft), key: "note").Init(() => Note.Value = Draft.Value), SubmitButton("Save note")], onSubmit: Save)
        .On(Events.Input, _ => Note.Value = Draft.Value)
        .Signals(Note, "")
        .PersistedSignals(Draft, "", "lab.session.draft");

    public static Patch Saved(Signals signals) => Patch.Widgets(Result($"Saved: {signals.Get(Note)}"));

    private static Widget Result(string text) => Container(key: "lab-result", child: Text(text));

    private static Widget Tick(int count) => Container(key: "lab-tick", child: Text($"Tick {count}"));

    public static Widget Notice(ShowSessionLab? returnTo) => Column(key: "lab-notice", spacing: 8, children: returnTo is null ? [] : [
        Text("Your session has ended."), Shell.Go(new ChooseSignIn(returnTo.Url), "Sign in again")]);

    /// <summary>Counts until the browser leaves, or until <paramref name="until"/>.</summary>
    public static async IAsyncEnumerable<Patch> Ticks(DateTimeOffset? until, [EnumeratorCancellation] CancellationToken cancellation)
    {
        for (var count = 1; until is null || DateTimeOffset.UtcNow < until; count++)
        {
            yield return Patch.Widgets(Tick(count));
            await Task.Delay(Interval, cancellation);
        }
    }
}
