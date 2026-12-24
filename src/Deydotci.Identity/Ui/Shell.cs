using Deydotci.Identity.Accounts;
using Deydotci.Identity.SignIn;
using Deydotci.Theme;

namespace Deydotci.Identity.Ui;

/// <summary>A clean server-rendered hidden input without Datastar signal binding.</summary>
internal sealed record HiddenField(string Name, string Value) : Widget
{
    protected override (bool Width, bool Height) Expands(RenderContext ctx) => (false, false);

    protected override void RenderCore(RenderContext ctx)
    {
        var el = ctx.Element("input", Key, (false, false)).Attr("type", "hidden").Attr("name", Name).Attr("value", Value);
        el.Open();
        el.Close();
    }
}

/// <summary>The centered editorial auth card and forms for the identity host. Every form posts natively with no script required.</summary>
internal static class Shell
{
    /// <summary>The layout around every page, which <c>Program.cs</c> gives to the pages' route group.</summary>
    public static Widget Layout(Widget body) =>
        Column(children: [
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                Link(new ShowApp(), DeydotciBrand.Wordmark(), navigation: LinkNavigation.Document).Class("dc-brand"),
                body,
            ]).Class("dc-auth-card"),
            Column(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
                DeydotciTheme.ModeButton(),
            ]).Class("dc-auth-footer"),
        ]).Class("dc-auth-frame");

    /// <summary>What a page puts inside the layout.</summary>
    public static Widget Content(string heading, IReadOnlyList<Widget?> content, string? subtitle = null) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 24, children: [
            Column(crossAxisAlignment: CrossAxisAlignment.Start, children: [
                Headline(heading),
                subtitle is null ? null : Text(subtitle, TextStyle.Muted),
            ]).Class("dc-auth-head"),
            .. content,
        ]);

    public static Widget Go(IRoute route, string label) => Link(route, Text(label), navigation: LinkNavigation.Document).Class("dc-link");

    public static Widget Links(IEnumerable<Provider> providers, string verb, Func<Provider, StartSignIn> route) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 10, children: [
            .. providers.Select(provider => Link(route(provider), Text($"{verb} {provider.Name}"), navigation: LinkNavigation.Document).Class("dc-provider-link")),
        ]).Class("dc-auth-providers");

    private static string Ident(string key, string name) => new([.. (key + "_" + name).Where(char.IsAsciiLetterOrDigit)]);

    private static Signal<string> Bind(string key, string name) => new(Ident(key, name));

    public static Widget Post(IRoute action, string label, IReadOnlyList<Widget?> children) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 12, tag: SemanticTag.Form, children: children)
            .Attr("method", "post").Attr("action", action.Url).Attr("aria-label", label);

    public static Widget Hidden(string key, string name, string value) => new HiddenField(name, value);

    public static Widget Input(string key, string label, string name, string value, InputType type = default) =>
        Field(label, TextField(Bind(key, name), type: type, name: name, required: true).Attr("value", value), key: Ident(key, name));

    public static Widget Submit(string label) => Row(mainAxisAlignment: MainAxisAlignment.End, children: [SubmitButton(label)]).Class("dc-form-actions");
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

    protected override Widget Scaffold() => Shell.Content(Heading, [
        Text(Message),
        Shell.Go(new ShowApp(), "Back to your organisations"),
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
