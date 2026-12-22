using Hyper;
using static Hyper.Widgets;

namespace Deydotci.Platform.Web;

internal static class Shell
{
    public static Widget Frame(string? signedInAs, IReadOnlyList<Widget?> content) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children: [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 16, children: [
                Link("/", Text("deydotci"), navigation: LinkNavigation.Document).Class("brand"),
                Expanded(SizedBox()),
                signedInAs is null ? null : Text($"Signed in as {signedInAs}").Class("muted"),
                signedInAs is null ? null : Forms.InlineForm("/sign-out", [RawButton(Text("Sign out"), submit: true).Class("button quiet")], "Sign out"),
            ]).Class("app-header"),
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children: content).Class("app-main"),
        ]).Class("app");

    public static Widget Section(string title, IReadOnlyList<Widget?> children, string? note = null) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 12, tag: SemanticTag.Section, children: [
            Text(title).Class("section-title"),
            note is null ? null : Text(note).Class("muted"),
            .. children,
        ]).Class("card");
}

/// <summary>A plain page for a refusal or a missing resource, with the matching status code.</summary>
public sealed record MessagePage(string Heading, string Message, int Status, Widget? Action = null) : Page
{
    public override string Title => $"{Heading} · deydotci";
    public override int StatusCode => Status;

    protected override Widget Scaffold() => Shell.Frame(null, [
        Shell.Section(Heading, [Text(Message), Action, Link("/", Text("Back to your organisations"), navigation: LinkNavigation.Document)]),
    ]);
}
