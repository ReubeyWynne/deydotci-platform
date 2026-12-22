using Deydotci.Web.Client;
using Deydotci.Web.SignIn;
using Deydotci.Web.Joining;
using Deydotci.Web.Organisation;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Home;

[Route("GET /")]
public sealed partial record ShowHome
{
    public static async Task<IResult> Handle(ShowHome route, IPlatformApi api, CancellationToken cancellation) => new HomePage(await api.GetSession(cancellation));
}

[Route("POST /sign-out")]
public sealed partial record SignOut
{
    public static async Task<IResult> Handle(SignOut route, IPlatformApi api, CancellationToken cancellation)
    {
        await api.SignOut(cancellation);
        return Results.Redirect(new ShowHome().Url);
    }
}

/// <summary>Signs in as any identity. The API has no such operation unless the development sign-in is on.</summary>
[Route("POST /dev/sign-in")]
public sealed partial record SignInForDevelopment
{
    public static async Task<IResult> Handle(SignInForDevelopment route, FormInput form, IPlatformApi api, CancellationToken cancellation)
    {
        await api.SignInForDevelopment(new() { Account = form.Id("identity") }, cancellation);
        return Results.Redirect(new ShowHome().Url);
    }
}

/// <summary>
/// The landing page. A signed-in identity sees its organisations and can provision another.
/// A visitor signs in through one of the registered providers.
/// With development sign-in on, anyone can also sign in as an existing identity.
/// </summary>
public sealed record HomePage(SessionView Session) : Page
{
    public override string Title => "deydotci";

    private bool Development => Session.DevelopmentAccounts is not null;

    protected override Widget Scaffold() => Shell.Frame(Session.Account?.DisplayName, [
        Session.Account is null ? null : Organisations(),
        Session.Account is not null || Session.Providers.Count == 0 ? null
            : Shell.Section("Sign in", [SignInLinks.For(Session.Providers, new ShowHome().Url)]),
        Session.Account is null && !Development ? null : Provision(),
        Session.Account is null || Session.Providers.Count == 0 ? null : SignIns(),
        Session.DevelopmentAccounts is not { Count: > 0 } accounts ? null : DevelopmentSignIn(accounts),
    ]);

    private Widget Organisations() => Shell.Section("Your organisations", Session.Organisations.Count == 0
        ? [Text("You aren't a member of any organisation yet.", TextStyle.Muted)]
        : [.. Session.Organisations.Select(organisation => Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
            Expanded(Row(children: [Shell.Go(new ShowOrganisation(organisation.Organisation), organisation.Name).Class("list-link")])),
            Text(Labels.Of(organisation.Storage), TextStyle.Muted),
        ]))]);

    private Widget Provision() => Shell.Section("Provision a root organisation", [
        Forms.Post(new ProvisionOrganisation(), "Provision a root organisation", [
            Forms.Input("provision", "Organisation name", "name"),
            Session.Account is null ? Forms.Input("provision", "Your name", "founder") : null,
            Forms.Choice("provision", "Storage", "storage", [
                new("shared", "Shared database, as one tenant among many"),
                new("dedicated", "Dedicated database, for this organisation alone"),
            ]),
            // A random ID, not one in time order, so that nobody can guess another visitor's pending request.
            Forms.Hidden("provision", "request", Guid.NewGuid().ToString("N")),
            Forms.Submit("Provision"),
        ]),
    ], "You become its founding administrator, with access to every unit.");

    private Widget SignIns()
    {
        var linked = Session.Providers.Where(provider => provider.Linked).Select(provider => provider.Name).ToArray();
        return Shell.Section("Your sign-ins", [
            Text(linked.Length == 0 ? "No provider is linked to this account." : "Linked: " + string.Join(", ", linked)).Class("linked-providers"),
            SignInLinks.ToLink(Session.Providers.Where(provider => !provider.Linked)),
        ], "Any linked provider opens this account. An organisation can choose which ones it accepts.");
    }

    private static Widget DevelopmentSignIn(IReadOnlyList<AccountView> accounts) => Shell.Section("Development sign-in", [
        .. accounts.Select(account => Forms.Post(new SignInForDevelopment(), $"Sign in as {account.DisplayName}", [
            Forms.Hidden("signin" + account.Id, "identity", account.Id),
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                Expanded(Text(account.DisplayName)),
                SubmitButton("Sign in", ButtonVariant.Outline),
            ]),
        ])),
    ], "This signs in without a provider. It is only for tests and local work.");
}
