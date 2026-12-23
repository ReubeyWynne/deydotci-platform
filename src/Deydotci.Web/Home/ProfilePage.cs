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
        return session.Account is { } account ? new ProfilePage(account, session.LinkedProviders) : Results.Redirect(new ChooseSignIn(route.Url).Url);
    }
}

/// <summary>The viewer's own account: their name, and the providers that open it.</summary>
public sealed record ProfilePage(AccountView Account, IReadOnlyList<ProviderView> LinkedProviders) : Page, IAccountPage
{
    public override string Title => "Profile · deydotci";
    public string? SignedInAs => Account.DisplayName;

    protected override Widget Scaffold() => Shell.Content([
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 6, children: [
            Headline(Account.DisplayName),
            Text("Your account across every organisation. Each organisation can know you by another name.", TextStyle.Muted),
        ]),
        LinkedProviders.Count == 0 ? null : SignIns(),
    ]);

    private Widget SignIns() => Shell.Section("Your sign-ins", [
        Text("Linked: " + string.Join(", ", LinkedProviders.Select(provider => provider.Name))).Class("linked-providers"),
        Shell.Go(new ChooseSignIn(new ShowProfile().Url, Link: true), "Link another sign-in"),
    ], "Any linked provider opens this account. Each organisation chooses which ones it accepts.");
}
