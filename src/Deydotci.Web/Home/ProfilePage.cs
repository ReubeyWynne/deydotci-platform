using Deydotci.Web.Client;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Home;

[Route("GET /profile")]
public sealed partial record ShowProfile
{
    public static async Task<IResult> Handle(ShowProfile route, IPlatformApi api, CancellationToken cancellation)
    {
        var session = await api.GetSession(cancellation);
        return session.Account is { } account ? new ProfilePage(account, session.Providers) : Results.Redirect(new ChooseSignIn(route.Url).Url);
    }
}

/// <summary>The viewer's own account: their name, and the providers that open it.</summary>
public sealed record ProfilePage(AccountView Account, IReadOnlyList<ProviderView> Providers) : Page, IAccountPage
{
    public override string Title => "Profile · deydotci";
    public string? SignedInAs => Account.DisplayName;

    protected override Widget Scaffold() => Shell.Content([
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 6, children: [
            Headline(Account.DisplayName),
            Text("Your account across every organisation. Each organisation can know you by another name.", TextStyle.Muted),
        ]),
        Providers.Count == 0 ? null : SignIns(),
    ]);

    private Widget SignIns()
    {
        var linked = Providers.Where(provider => provider.Linked).Select(provider => provider.Name).ToArray();
        return Shell.Section("Your sign-ins", [
            Text(linked.Length == 0 ? "No provider is linked to this account." : "Linked: " + string.Join(", ", linked)).Class("linked-providers"),
            SignInLinks.ToLink(Providers.Where(provider => !provider.Linked), new ShowProfile().Url),
        ], "Any linked provider opens this account. An organisation can choose which ones it accepts.");
    }
}
