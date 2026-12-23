using Deydotci.Web.Client;
using Deydotci.Web.Joining;
using Deydotci.Web.Organisation;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;

namespace Deydotci.Web.Home;

[Route("GET /")]
public sealed partial record ShowHome
{
    public static async Task<IResult> Handle(ShowHome route, IPlatformApi api, CancellationToken cancellation) =>
        new HomePage(await api.GetSession(cancellation));
}

/// <summary>
/// The landing page. A signed-in identity sees its organisations as a clean ledger and provisions new ones
/// in a slide-over drawer. A visitor goes to the identity host, which finds their provider.
/// This page never lists the providers, because each one belongs to a customer.
/// </summary>
public sealed record HomePage(SessionView Session) : Page
{
    private const string ProvisionDrawer = "provision-org";

    public override string Title => "deydotci";

    protected override Widget Scaffold() => Shell.Frame(Session.Account?.DisplayName, [
        Session.Account is null ? SignIn() : SignedIn(),
    ]);

    private Widget SignIn() => Shell.Section("Sign in", [
        Shell.Go(new ChooseSignIn(), "Sign in"),
    ], "Continue with your organisation's sign-in.");

    private Widget SignedIn() => Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 36, children: [
        Row(children: [
            Expanded(Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                Headline("Your organisations"),
                Text("Select a workspace to manage units, members, workforce, and attendance.", TextStyle.Muted),
            ]).Class("dc-page-head-copy")),
            Row(children: [
                Button("Provision organisation", variant: ButtonVariant.Primary, command: Command.ShowModal(ProvisionDrawer)),
            ]).Class("dc-page-head-actions"),
        ]).Class("dc-page-head"),
        Session.Organisations.Count == 0
            ? Text("You aren't a member of any organisation yet.", TextStyle.Muted)
            : Column(crossAxisAlignment: CrossAxisAlignment.Stretch, children: [
                .. Session.Organisations.Select(organisation => Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                    Expanded(Shell.Go(new ShowOrganisation(organisation.Organisation), organisation.Name, "dc-plain-link entry-name list-link")),
                    Text(Labels.Of(organisation.Storage), TextStyle.Muted),
                ]).Class("dc-ledger-row")),
            ]).Class("dc-ledger"),
        Session.LinkedProviders.Count == 0 ? null : SignIns(),
        Shell.Drawer(ProvisionDrawer, "Provision a root organisation",
            Forms.Post(new ProvisionOrganisation(), "Provision a root organisation", [
                Forms.Input("provision", "Organisation name", "name"),
                Forms.Choice("provision", "Storage", "storage", [
                    new("shared", "Shared database, as one tenant among many"),
                    new("dedicated", "Dedicated database, for this organisation alone. Our staff approve it first"),
                ]),
                // A random ID, not one in time order, so that nobody can guess another visitor's pending request.
                Forms.Hidden("provision", "request", Guid.NewGuid().ToString("N")),
                Forms.Submit("Provision"),
            ], formKey: ProvisionDrawer, enhance: false),
            "You become its founding administrator, with access to every unit."),
    ]);

    private Widget SignIns() => Shell.Section("Your sign-ins", [
        Text("Linked: " + string.Join(", ", Session.LinkedProviders.Select(provider => provider.Name))).Class("linked-providers"),
        Shell.Go(new ChooseSignIn(Link: true), "Link another sign-in"),
    ], "Any linked provider opens this account. Each organisation chooses which ones it accepts.");
}
