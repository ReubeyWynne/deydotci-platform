using Deydotci.Web.Client;
using Deydotci.Web.Ui;

namespace Deydotci.Web.SignIn;

/// <summary>
/// Starts a sign-in at a provider. The API first says whether it can start, so that a refusal is a page. The host then
/// sends the browser to the provider from <c>/auth</c>.
/// </summary>
[Route("GET /sign-in/{Provider}")]
public sealed partial record StartSignIn(string Provider, string? ReturnTo = null, bool? Fresh = null, bool? Link = null)
{
    public static Task<IResult> Handle(StartSignIn route, IPlatformApi api, CancellationToken cancellation) =>
        Start(route, api, cancellation).OrStepUp(new StartSignIn(route.Provider, Link: true).Url);

    private static async Task<IResult> Start(StartSignIn route, IPlatformApi api, CancellationToken cancellation)
    {
        await api.CheckSignIn(route.Provider, route.Link == true, cancellation);
        return Results.Redirect(new Challenge(route.Provider, route.ReturnTo, route.Fresh, route.Link).Url);
    }
}

/// <summary>The host that holds the provider's settings answers this one.</summary>
[Route("GET /auth/{Provider}", External = true)]
public sealed partial record Challenge(string Provider, string? ReturnTo = null, bool? Fresh = null, bool? Link = null);

[Route("GET /sign-in/failed")]
public sealed partial record SignInFailed
{
    public static Page Handle(SignInFailed route) =>
        new MessagePage("Can't do that", "The sign-in didn't finish. Go back and try again.", StatusCodes.Status400BadRequest);
}

/// <summary>The browser arrives here from the provider.</summary>
[Route("GET /sign-in/complete")]
public sealed partial record CompleteSignIn
{
    public static async Task<IResult> Handle(CompleteSignIn route, IPlatformApi api, CancellationToken cancellation) =>
        await api.CompleteSignIn(cancellation) switch
        {
            { Unknown: { } unknown } => new ConfirmSignInPage(unknown),
            var opened => Results.Redirect(opened.ReturnTo!),
        };
}

[Route("POST /sign-in/register")]
public sealed partial record CreateAccount
{
    public static async Task<IResult> Handle(CreateAccount route, FormInput form, IPlatformApi api, CancellationToken cancellation) =>
        Results.Redirect((await api.RegisterAccount(new() { Account = form.Text("account"), Name = form.Text("name") }, cancellation)).ReturnTo!);
}

[Route("POST /sign-in/link")]
public sealed partial record LinkSignIn
{
    public static Task<IResult> Handle(LinkSignIn route, FormInput form, IPlatformApi api, CancellationToken cancellation) =>
        Link(form, api, cancellation).OrStepUp(new StartSignIn(form.Id("provider"), Link: true).Url);

    private static async Task<IResult> Link(FormInput form, IPlatformApi api, CancellationToken cancellation) =>
        Results.Redirect((await api.LinkAccount(new() { Account = form.Text("account"), Identity = form.Text("identity") }, cancellation)).ReturnTo!);
}
