using Deydotci.Identity.Accounts;
using Deydotci.Identity.Ui;

namespace Deydotci.Identity.SignIn;

/// <summary>
/// Asks for a work email address instead of listing providers, because each provider belongs to a customer.
/// <see cref="Unknown"/> is an address that led to none.
/// </summary>
public sealed record ChooseSignInPage(ChooseSignIn Request, IReadOnlyList<Account>? DevelopmentAccounts, string? Unknown = null) : Page
{
    private string Heading => Request.Link == true ? "Link another sign-in" : "Sign in";

    public override string Title => Heading + " · deydotci";
    public override int StatusCode => Unknown is null ? StatusCodes.Status200OK : StatusCodes.Status400BadRequest;

    protected override Widget Scaffold() => Shell.Content(Heading, [
        Shell.Post(new FindSignIn(), "Find your sign-in", [
            Unknown is null ? null : Text("We can't find a sign-in for that address. Check it, or ask your organisation's administrator how to sign in.").Attr("role", "alert"),
            Shell.Input("find", "Work email address", "email", Unknown ?? "", InputType.Email),
            Shell.Hidden("find", "returnTo", Request.ReturnTo ?? "/"),
            Request.Fresh == true ? Shell.Hidden("find", "fresh", "true") : null,
            Request.Link == true ? Shell.Hidden("find", "link", "true") : null,
            Shell.Submit("Continue"),
        ]),
        DevelopmentAccounts is null ? null : Development(DevelopmentAccounts),
    ], "Your email address leads to your organisation's identity provider. We don't store it.");

    private Widget Development(IReadOnlyList<Account> accounts) => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 14, children: [
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 2, children: [
            Heading(HeadingLevel.H2, "Development sign-in", TextStyle.Title),
            Text("This signs in without a provider. It is only for tests and local work.", TextStyle.Muted),
        ]),
        Shell.Post(new SignInForDevelopment(), "Sign in as a new person", [
            Shell.Input("new", "Your name", "name", ""),
            Shell.Hidden("new", "returnTo", Request.ReturnTo ?? "/"),
            Shell.Submit("Create account"),
        ]),
        accounts.Count == 0 ? null : Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 8, children: [
            .. accounts.Select(account => Shell.Post(new SignInForDevelopment(), $"Sign in as {account.DisplayName}", [
                Shell.Hidden("signin" + account.Id.ToString("N"), "identity", account.Id.ToString("N")),
                Shell.Hidden("signin" + account.Id.ToString("N"), "returnTo", Request.ReturnTo ?? "/"),
                Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                    Expanded(Text(account.DisplayName)),
                    SubmitButton("Sign in", ButtonVariant.Outline),
                ]),
            ])),
        ]),
    ]).Class("dc-auth-dev");
}

/// <summary>Shows a provider account that nobody holds. A signed-in person can link it. Anybody else can create an account.</summary>
public sealed record ConfirmSignInPage(VerifiedSignIn Pending, Provider Provider, Account? Current) : Page
{
    public override string Title => "Confirm your sign-in · deydotci";

    protected override Widget Scaffold() => Current is { } current ? LinkTo(current) : Create();

    private Widget Create() => Shell.Content("Create your account", [
        Shell.Post(new CreateAccount(), "Create your account", [
            Shell.Input("register", "Your name", "name", Pending.Name is { Length: > AccountRules.LongestName } name ? name[..AccountRules.LongestName] : Pending.Name ?? ""),
            Shell.Hidden("register", "account", Pending.Key),
            Shell.Submit("Create account"),
        ]),
        Text("If you already have an account here, don't create another. Go back, sign in the way you did before, and then link this provider.", TextStyle.Muted),
        Shell.Go(new ChooseSignIn(Pending.ReturnTo), "Back to sign-in"),
    ], $"This is the first time that anyone has signed in with this {Provider.Name} account.");

    private Widget LinkTo(Account current) => Shell.Content($"Link {Provider.Name} to your account", [
        Text(Pending.Name is { Length: > 0 } name ? $"You signed in to {Provider.Name} as {name}." : $"You signed in to {Provider.Name}."),
        Shell.Post(new LinkSignIn(), "Link this sign-in", [
            Shell.Hidden("link", "account", Pending.Key),
            Shell.Hidden("link", "identity", current.Id.ToString("N")),
            Shell.Submit("Link this sign-in"),
        ]),
        Shell.Go(new ShowApp(), "Don't link it"),
    ], $"Afterwards, either sign-in opens the account of {current.DisplayName}.");
}

/// <summary>Asks for a new sign-in through a linked provider before a link, and then returns to the link.</summary>
public sealed record StepUpPage(IReadOnlyList<Provider> Linked, string ReturnTo) : Page
{
    public override string Title => "Sign in again · deydotci";
    public override int StatusCode => StatusCodes.Status403Forbidden;

    public static async Task<IResult> ForAsync(Guid account, StartSignIn link, Providers providers, AccountStore accounts, CancellationToken cancellation)
    {
        var linked = await accounts.LinkedAsync(account, cancellation);
        return new StepUpPage([.. providers.All.Where(provider => linked.Contains(provider.Key))], link.Url);
    }

    protected override Widget Scaffold() => Shell.Content("Sign in again to continue", [
        Linked.Count == 0 ? Text("None of the providers that are linked to your account can do this.", TextStyle.Muted)
            : Shell.Links(Linked, "Sign in again with", provider => new(provider.Key, ReturnTo, true)),
        Shell.Go(new ShowApp(), "Back to your organisations"),
    ], $"This needs a sign-in from the last {StepUp.Window.TotalMinutes:0} minutes.");
}
