using Deydotci.Platform.Identity;
using Deydotci.Platform.Tenancy;
using Hyper;
using static Hyper.Widgets;

namespace Deydotci.Platform.Web;

/// <summary>
/// The landing page. A signed-in identity sees its organisations and can provision another.
/// With development sign-in on, anyone can sign in as an existing identity. It stands in for OIDC sign-in.
/// </summary>
public sealed record HomePage(IdentityAccount? Account, (IdentityMembership Link, OrganisationPlacement Placement)[] Memberships, IdentityAccount[] DevelopmentIdentities,
    bool DevelopmentSignIn, Guid ProvisioningRequest) : Page
{
    public override string Title => "deydotci";

    protected override Widget Scaffold() => Shell.Frame(Account?.DisplayName, [
        Account is null ? null : Shell.Section("Your organisations", Memberships.Length == 0
            ? [Text("You aren't a member of any organisation yet.").Class("muted")]
            : [.. Memberships.Select(m => Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
                Expanded(Link($"/orgs/{m.Placement.Organisation.ToTenantId()}", Text(m.Placement.Name), navigation: LinkNavigation.Document).Class("list-link")),
                Text(m.Placement.Storage == StorageChoice.Dedicated ? "dedicated database" : "shared database").Class("status storage"),
            ]))]),
        Shell.Section("Provision a root organisation", [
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
        !DevelopmentSignIn || DevelopmentIdentities.Length == 0 ? null : Shell.Section("Development sign-in", [
            .. DevelopmentIdentities.Select(identity => Forms.Form("/dev/sign-in", [
                Forms.Hidden("signin" + identity.Id.ToString("N"), "identity", identity.Id.ToString("N")),
                Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                    Expanded(Text(identity.DisplayName)),
                    RawButton(Text("Sign in"), submit: true).Class("button quiet"),
                ]),
            ], $"Sign in as {identity.DisplayName}")),
        ], "This stands in for OIDC sign-in and is off outside development."),
    ]);
}
