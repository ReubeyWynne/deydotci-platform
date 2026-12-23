using Deydotci.Identity.Accounts;
using Deydotci.Identity.Ui;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace Deydotci.Identity.SignIn;

/// <summary>Whether anyone may sign in as any account. It is only for tests and local work.</summary>
public sealed record DevelopmentSignInOption(bool On);

/// <summary>Asks for a work email address, which leads to the provider. An app that already knows the provider goes straight to <see cref="StartSignIn"/>.</summary>
[Route("GET /sign-in")]
public sealed partial record ChooseSignIn(string? ReturnTo = null, bool? Fresh = null, bool? Link = null)
{
    public static async Task<Page> Handle(ChooseSignIn route, DevelopmentSignInOption development, AccountStore accounts, CancellationToken cancellation) =>
        new ChooseSignInPage(route with { ReturnTo = ProviderSignIn.LocalPath(route.ReturnTo) },
            development.On && route.Link != true ? await accounts.AllAsync(cancellation) : null);
}

/// <summary>
/// Finds the provider for a work email address. The address arrives in the body, so that no log of addresses holds it, and
/// this host forgets it again.
/// </summary>
[Route("POST /sign-in/find")]
public sealed partial record FindSignIn
{
    public static IResult Handle(FindSignIn route, FormInput form, Providers providers)
    {
        var (email, fresh, link) = (form.Text("email"), form.Text("fresh") == "true", form.Text("link") == "true");
        var returnTo = ProviderSignIn.LocalPath(form.Text("returnTo"));
        return providers.ForEmail(email) is { } provider
            ? Results.LocalRedirect(new StartSignIn(provider.Key, returnTo, fresh ? true : null, link ? true : null).Url)
            : new ChooseSignInPage(new(returnTo, fresh ? true : null, link ? true : null), null, email);
    }
}

/// <summary>Sends the browser to a provider. A link first needs an open session with a recent sign-in.</summary>
[Route("GET /sign-in/{Provider}")]
public sealed partial record StartSignIn(string Provider, string? ReturnTo = null, bool? Fresh = null, bool? Link = null)
{
    public static async Task<IResult> Handle(StartSignIn route, HttpContext http, Providers providers, AccountStore accounts, TimeProvider clock, CancellationToken cancellation)
    {
        providers.Find(route.Provider);
        if (route.Link != true) return ProviderSignIn.Challenge(route.Provider, route.ReturnTo, route.Fresh == true, null);
        if (await accounts.FindAsync(Session.AccountOf(http.User), cancellation) is not { } account)
            throw new RefusedException(StatusCodes.Status401Unauthorized, "Sign in before you link another provider.");
        return StepUp.Find(Session.SignInsOf(http.User), clock.GetUtcNow()) is null
            ? await StepUpPage.ForAsync(account.Id, route, providers, accounts, cancellation)
            : ProviderSignIn.Challenge(route.Provider, route.ReturnTo, true, account.Id);
    }
}

[Route("GET /sign-in/failed")]
public sealed partial record SignInFailed
{
    public static Page Handle(SignInFailed route) =>
        new MessagePage("Can't do that", "The sign-in didn't finish. Go back and try again.", StatusCodes.Status400BadRequest);
}

/// <summary>
/// The browser arrives here from the provider. A known provider account opens its person's session. An unknown one changes
/// nothing until the person confirms that they want a new account or a link.
/// </summary>
[Route("GET /sign-in/complete")]
public sealed partial record CompleteSignIn
{
    public static async Task<IResult> Handle(CompleteSignIn route, HttpContext http, Providers providers, AccountStore accounts, TimeProvider clock, CancellationToken cancellation)
    {
        var pending = await ProviderSignIn.PendingAsync(http, clock.GetUtcNow()) ?? throw Expired();
        var current = await accounts.FindAsync(Session.AccountOf(http.User), cancellation);
        if (pending.LinkTo is { } expected && current?.Id != expected) throw await AbandonAsync(http, SessionChanged);
        if (await accounts.BindingAsync(pending.Account, cancellation) is not { } binding)
            return new ConfirmSignInPage(pending, providers.Find(pending.Account.Provider), current);
        if (pending.LinkTo is { } linking && binding.AccountId != linking) throw await AbandonAsync(http, "That sign-in already belongs to another account.");
        return await OpenAsync(http, binding.AccountId, pending);
    }

    internal const string SessionChanged = "Your session changed while you were linking a provider. Sign in and try again.";

    internal static async Task<IResult> OpenAsync(HttpContext http, Guid account, VerifiedSignIn pending)
    {
        await Session.OpenAsync(http, account, pending.SignIn);
        await ProviderSignIn.ForgetPendingAsync(http);
        return Results.LocalRedirect(pending.ReturnTo);
    }

    /// <summary>The pending sign-in, when it is still the one that the person saw.</summary>
    internal static async Task<VerifiedSignIn> ConfirmedAsync(HttpContext http, IFormCollection form, TimeProvider clock) =>
        await ProviderSignIn.PendingAsync(http, clock.GetUtcNow()) is { } pending && form["account"] == pending.Key ? pending : throw Expired();

    internal static async Task<RefusedException> AbandonAsync(HttpContext http, string reason)
    {
        await ProviderSignIn.ForgetPendingAsync(http);
        return new(StatusCodes.Status409Conflict, reason);
    }

    internal static RefusedException Expired() => new(StatusCodes.Status400BadRequest, "This sign-in has expired. Go back and sign in again.");
}

[Route("POST /sign-in/register")]
public sealed partial record CreateAccount
{
    public static async Task<IResult> Handle(CreateAccount route, FormInput form, HttpContext http, AccountStore accounts, TimeProvider clock, CancellationToken cancellation)
    {
        var pending = await CompleteSignIn.ConfirmedAsync(http, form.Values, clock);
        if (pending.LinkTo is not null) throw CompleteSignIn.Expired();
        return await CompleteSignIn.OpenAsync(http, await accounts.RegisterAsync(form.Text("name"), pending.Account, cancellation), pending);
    }
}

[Route("POST /sign-in/link")]
public sealed partial record LinkSignIn
{
    public static async Task<IResult> Handle(LinkSignIn route, FormInput form, HttpContext http, Providers providers, AccountStore accounts, TimeProvider clock, CancellationToken cancellation)
    {
        var pending = await CompleteSignIn.ConfirmedAsync(http, form.Values, clock);
        // The request names the account that the page showed, in case the session changed in another tab since.
        if (await accounts.FindAsync(Session.AccountOf(http.User), cancellation) is not { } current || form.Text("identity") != current.Id.ToString("N")
            || pending.LinkTo is { } expected && expected != current.Id)
            throw await CompleteSignIn.AbandonAsync(http, CompleteSignIn.SessionChanged);
        var session = Session.SignInsOf(http.User);
        // The new account's own sign-in doesn't count. It is in the pending cookie, not in the session.
        if (StepUp.Find(session, clock.GetUtcNow()) is null)
        {
            await ProviderSignIn.ForgetPendingAsync(http);
            return await StepUpPage.ForAsync(current.Id, new(pending.Account.Provider, pending.ReturnTo, Link: true), providers, accounts, cancellation);
        }
        await accounts.LinkAsync(current.Id, pending.Account, session, cancellation);
        return await CompleteSignIn.OpenAsync(http, current.Id, pending);
    }
}

/// <summary>Signs in as an existing account, or as a new one with the given name. It exists only while the development sign-in is on.</summary>
[Route("POST /development/sign-in")]
public sealed partial record SignInForDevelopment
{
    public static async Task<IResult> Handle(SignInForDevelopment route, FormInput form, HttpContext http, DevelopmentSignInOption development, AccountStore accounts,
        TimeProvider clock, CancellationToken cancellation)
    {
        if (!development.On) throw new RefusedException(StatusCodes.Status404NotFound, "This doesn't exist.");
        var account = !Guid.TryParseExact(form.Text("identity"), "N", out var id) ? await accounts.RegisterAsync(form.Text("name"), null, cancellation)
            : (await accounts.FindAsync(id, cancellation) ?? throw new RefusedException(StatusCodes.Status404NotFound, "This account doesn't exist.")).Id;
        await Session.OpenAsync(http, account, new(CompletedSignIn.Development, clock.GetUtcNow()));
        return Results.LocalRedirect(ProviderSignIn.LocalPath(form.Text("returnTo")));
    }
}

/// <summary>Leads somebody who opens this host itself to the app.</summary>
[Route("GET /")]
public sealed partial record ShowApp
{
    public static IResult Handle(ShowApp route, WebClient web) => Results.Redirect(web.Address.ToString());
}
