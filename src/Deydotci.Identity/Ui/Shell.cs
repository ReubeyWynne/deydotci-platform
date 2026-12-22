using Deydotci.Identity.Accounts;
using Deydotci.Identity.SignIn;

namespace Deydotci.Identity.Ui;

/// <summary>The frame and the forms of this host's few pages. Each form posts and redirects, so every page works without script.</summary>
internal static class Shell
{
    public const string Css = """
        .platform { box-sizing: border-box; width: 100%; max-width: 40rem; margin-inline: auto; padding: 1.5rem 1.25rem 3rem; height: auto; min-height: 100%; }
        .platform a:not(.brand) { color: var(--ui-accent); text-decoration: underline; text-underline-offset: 0.2em; }
        .brand { font-weight: 700; color: var(--hw-ink); text-decoration: none; }
        """;

    public static Widget Frame(IReadOnlyList<Widget?> content) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children:
            [Row(children: [Go(new ShowApp(), "deydotci").Class("brand")]), Rule(), .. content]).Class("platform");

    public static Widget Section(string title, IReadOnlyList<Widget?> children, string? note = null) =>
        Panel(title, Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 16, children: [note is null ? null : Text(note, TextStyle.Muted), .. children]));

    public static Widget Go(IRoute route, string label) => Link(route, Text(label), navigation: LinkNavigation.Document);

    public static Widget Links(IEnumerable<Provider> providers, string verb, Func<Provider, StartSignIn> route) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 8, children: [.. providers.Select(provider => Go(route(provider), $"{verb} {provider.Name}"))]);

    private static string Ident(string key, string name) => new([.. (key + "_" + name).Where(char.IsAsciiLetterOrDigit)]);

    private static Signal<string> Bind(string key, string name) => new(Ident(key, name));

    public static Widget Post(IRoute action, string label, IReadOnlyList<Widget?> children) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 12, tag: SemanticTag.Form, children: children)
            .Attr("method", "post").Attr("action", action.Url).Attr("aria-label", label);

    public static Widget Hidden(string key, string name, string value) =>
        SizedBox(width: 0, height: 0, child: RawInput(Bind(key, name), name: name).Attr("value", value).Attr("hidden", "hidden"));

    public static Widget Input(string key, string label, string name, string value) =>
        Field(label, TextField(Bind(key, name), name: name, required: true).Attr("value", value), key: Ident(key, name));

    public static Widget Submit(string label) => Row(mainAxisAlignment: MainAxisAlignment.End, children: [SubmitButton(label)]);
}

/// <summary>A submitted form.</summary>
public sealed class FormInput(IFormCollection values)
{
    /// <summary>ASP.NET Core calls this for a route that takes a form. A request without one is a bad request.</summary>
    public static async ValueTask<FormInput?> BindAsync(HttpContext http) =>
        http.Request.HasFormContentType ? new(await http.Request.ReadFormAsync(http.RequestAborted)) : null;

    public IFormCollection Values => values;

    public string Text(string name) => values[name].ToString();
}

/// <summary>A plain page for a refusal, with the matching status code.</summary>
public sealed record MessagePage(string Heading, string Message, int Status) : Page
{
    public override string Title => $"{Heading} · deydotci";
    public override int StatusCode => Status;

    protected override Widget Scaffold() => Shell.Frame([Shell.Section(Heading, [Text(Message), Shell.Go(new ShowApp(), "Back to your organisations")])]);

    public static async ValueTask<object?> ShowRefusalsAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (RefusedException ex)
        {
            return new MessagePage(ex.Status switch
            {
                StatusCodes.Status401Unauthorized => "Sign in first",
                StatusCodes.Status404NotFound => "Not found",
                _ => "Can't do that",
            }, ex.Message, ex.Status);
        }
    }
}
