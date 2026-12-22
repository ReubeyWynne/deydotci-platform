using Deydotci.Platform.Identity;
using Deydotci.Platform.Tenancy;
using Hyper;
using static Hyper.Widgets;

namespace Deydotci.Platform.Web;

/// <summary>
/// The landing page. A signed-in identity sees its organisations and can provision another.
/// A visitor signs in through one of the registered providers.
/// With development sign-in on, anyone can also sign in as an existing identity.
/// </summary>
public sealed record HomePage(IdentityAccount? Account, (IdentityMembership Link, OrganisationPlacement Placement)[] Memberships, IdentityAccount[] DevelopmentIdentities,
    bool DevelopmentSignIn, Guid ProvisioningRequest, IdentityProviders Providers, string[] LinkedProviders) : Page
{
    public override string Title => "deydotci";

    protected override Widget Scaffold() => Shell.Frame(Account?.DisplayName, [
        Account is null ? null : Shell.Section("Your organisations", Memberships.Length == 0
            ? [Text("You aren't a member of any organisation yet.").Class("muted")]
            : [.. Memberships.Select(m => Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
                Expanded(Link($"/orgs/{m.Placement.Organisation.ToTenantId()}", Text(m.Placement.Name), navigation: LinkNavigation.Document).Class("list-link")),
                Text(m.Placement.Storage == StorageChoice.Dedicated ? "dedicated database" : "shared database").Class("status storage"),
            ]))]),
        Account is not null || Providers.All.Count == 0 ? null : Shell.Section("Sign in", [SignInLinks.For(Providers.All, "/")]),
        Account is null && !DevelopmentSignIn ? null : Shell.Section("Provision a root organisation", [
            Forms.Form("/organisations", [
                Forms.Field("provision", "Organisation name", "name"),
                Account is null ? Forms.Field("provision", "Your name", "founder") : Forms.Hidden("provision", "founder", Account.DisplayName),
                Forms.Choice("provision", "Storage", "storage", [
                    new("shared", "Shared database, as one tenant among many"),
                    new("dedicated", "Dedicated database, for this organisation alone"),
                ]),
                Forms.Hidden("provision", "request", ProvisioningRequest.ToString("N")),
                Forms.Submit("Provision"),
            ], "Provision a root organisation"),
        ], "You become its founding administrator, with access to every unit."),
        Account is null || Providers.All.Count == 0 ? null : Shell.Section("Your sign-ins", [
            Text(LinkedProviders.Length == 0 ? "No provider is linked to this account." : "Linked: " + string.Join(", ", LinkedProviders.Select(Providers.NameOf))).Class("linked-providers"),
            SignInLinks.For(Providers.All.Where(p => !LinkedProviders.Contains(p.Key)), "/", "Link", "&link=true"),
        ], "Any linked provider opens this account. An organisation can choose which ones it accepts."),
        !DevelopmentSignIn || DevelopmentIdentities.Length == 0 ? null : Shell.Section("Development sign-in", [
            .. DevelopmentIdentities.Select(identity => Forms.Form("/dev/sign-in", [
                Forms.Hidden("signin" + identity.Id.ToString("N"), "identity", identity.Id.ToString("N")),
                Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                    Expanded(Text(identity.DisplayName)),
                    RawButton(Text("Sign in"), submit: true).Class("button quiet"),
                ]),
            ], $"Sign in as {identity.DisplayName}")),
        ], "This signs in without a provider. It is only for tests and local work."),
    ]);
}
