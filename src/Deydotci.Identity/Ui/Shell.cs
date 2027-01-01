using Deydotci.Identity.Accounts;
using Deydotci.Identity.SignIn;
using Deydotci.Theme;

namespace Deydotci.Identity.Ui;

/// <summary>The centered editorial auth card and forms for the identity host. Its pages load no script at all.</summary>
internal static class Shell
{
    /// <summary>The layout around every page, which <c>Program.cs</c> gives to the pages' route group.</summary>
    public static Widget Layout(Widget body) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Center, children: [
            Spacer(),
            Container(width: Length.FromViewport(448), padding: EdgeInsets.All(28), color: Colors.Surface, border: new BorderSide(Colors.Border), radius: Radius.Lg,
                child: Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 20, children: [
                    DeydotciBrand.Wordmark(new ShowApp()),
                    body,
                ])),
            Spacer(),
        ]);

    /// <summary>What a page puts inside the layout.</summary>
    public static Widget Content(string heading, IReadOnlyList<Widget?> content, string? subtitle = null) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children: [
            Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 8, children: [
                Headline(heading),
                subtitle is null ? null : Text(subtitle, TextStyle.Muted),
            ]),
            Rule(),
            .. content,
        ]);

    public static Widget Links(IEnumerable<Provider> providers, string verb, Func<Provider, StartSignIn> route) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 10, children: [
            .. providers.Select(provider => GoButton(route(provider), $"{verb} {provider.Name}")),
        ]);

    private static string Ident(string key, string name) => new([.. (key + "_" + name).Where(char.IsAsciiLetterOrDigit)]);

    public static Widget Post(IRoute action, string label, IReadOnlyList<Widget?> children) =>
        PostForm(action, children).Attr("aria-label", label);

    public static Widget Input(string key, string label, string name, string value, InputType type = default) =>
        Field(label, TextField(name, type, value, required: true), key: Ident(key, name));

    public static Widget Submit(string label) => Row(mainAxisAlignment: MainAxisAlignment.End, children: [SubmitButton(label)]);
}

/// <summary>A page of this host. No script runs here, because nothing should be able to read what someone types to sign in.</summary>
public abstract record IdentityPage : Page
{
    public sealed override PageScripts Scripts => PageScripts.None;

    /// <summary>The layout centres its card between two spacers, so it needs the height of the window.</summary>
    public sealed override bool DocumentScroll => false;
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
public sealed record MessagePage(string Heading, string Message, int Status) : IdentityPage
{
    public override string Title => $"{Heading} · deydotci";
    public override int StatusCode => Status;

    protected override Widget Scaffold() => Shell.Content(Heading, [
        Text(Message),
        Go(new ShowApp(), "Back to your organisations"),
    ]);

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
