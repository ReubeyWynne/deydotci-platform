using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Hyper;
using static Hyper.Widgets;

namespace Deydotci.Platform.Web;

internal static class SignInLinks
{
    /// <summary>One link for each provider. They are documents, not Datastar requests, because they leave the site.</summary>
    public static Widget For(IEnumerable<IdentityProvider> providers, string returnTo, string verb = "Sign in with", string options = "") =>
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 8, children: [
            .. providers.Select(provider => Link($"/sign-in/{provider.Key}?returnTo={Uri.EscapeDataString(returnTo)}{options}",
                Text($"{verb} {provider.Name}"), navigation: LinkNavigation.Document).Class("provider-link")),
        ]);
}

/// <summary>The ways to sign in again for a sensitive action: the linked providers that the organisation accepts.</summary>
internal static class StepUpLinks
{
    public static Widget For(SignInRequirement requirement, IdentityProvider[] linked, string returnTo)
    {
        var usable = linked.Where(p => requirement.Providers.Length == 0 || requirement.Providers.Contains(p.Key)).ToArray();
        return usable.Length == 0
            ? Text("None of the providers that are linked to your account can do this.").Class("muted")
            : SignInLinks.For(usable, returnTo, "Sign in again with", "&fresh=true");
    }
}

/// <summary>Refuses a sensitive action until the person signs in again, and offers to do that.</summary>
public sealed record StepUpPage(string? SignedInAs, SignInRequirement Requirement, string ReturnTo, IdentityProvider[] Linked) : Page
{
    public override string Title => "Sign in again · deydotci";
    public override int StatusCode => StatusCodes.Status403Forbidden;

    protected override Widget Scaffold() => Shell.Frame(SignedInAs, [
        Shell.Section("Sign in again to continue", [
            Text(Requirement.Reason),
            StepUpLinks.For(Requirement, Linked, ReturnTo),
            Link("/", Text("Back to your organisations"), navigation: LinkNavigation.Document),
        ]),
    ]);
}

/// <summary>
/// Shows a provider account that no identity holds. A signed-in person can link it. Anybody else can create an account.
/// </summary>
public sealed record ConfirmSignInPage(VerifiedSignIn Pending, string ProviderName, IdentityAccount? Current) : Page
{
    public override string Title => "Confirm your sign-in · deydotci";

    protected override Widget Scaffold() => Shell.Frame(Current?.DisplayName, [
        Current is null
            ? Shell.Section("Create your account", [
                Forms.Form("/sign-in/register", [
                    Forms.Field("register", "Your name", "name", Name(Pending.Name)),
                    Forms.Hidden("register", "account", Pending.Account.Key.ToString("N")),
                    Forms.Submit("Create account"),
                ], "Create your account"),
                Text("If you already have an account here, don't create another. Go back, sign in the way you did before, and then link this provider.").Class("muted"),
                Link("/", Text("Back to sign-in"), navigation: LinkNavigation.Document),
            ], $"This is the first time that anyone has signed in with this {ProviderName} account.")
            : Shell.Section($"Link {ProviderName} to your account", [
                Text(Pending.Name is { Length: > 0 } name
                    ? $"You signed in to {ProviderName} as {name}."
                    : $"You signed in to {ProviderName}."),
                Forms.Form("/sign-in/link", [
                    Forms.Hidden("link", "account", Pending.Account.Key.ToString("N")),
                    Forms.Hidden("link", "identity", Current.Identity.ToString()),
                    Forms.Submit("Link this sign-in"),
                ], "Link this sign-in"),
                Link("/", Text("Don't link it"), navigation: LinkNavigation.Document),
            ], $"Afterwards, either sign-in opens the account of {Current.DisplayName}."),
    ]);

    private static string Name(string? name) => name is { Length: > DisplayName.MaxLength } ? name[..DisplayName.MaxLength] : name ?? "";
}

/// <summary>Tells a member what the organisation's sign-in policy still needs, and offers the providers that meet it.</summary>
public sealed record SignInRequiredPage(string Organisation, string Path, SignInRequirement Requirement, IdentityProviders Providers) : Page
{
    public override string Title => $"Sign in to {Organisation} · deydotci";
    public override int StatusCode => StatusCodes.Status403Forbidden;

    protected override Widget Scaffold() => Shell.Frame(null, [
        Shell.Section($"Sign in again to open {Organisation}", [
            Text(Requirement.Reason),
            SignInLinks.For(Providers.All.Where(p => Requirement.Providers.Length == 0 || Requirement.Providers.Contains(p.Key)), Path,
                options: Requirement.MaxAge is null ? "" : "&fresh=true"),
            Text("The provider must be linked to your account first. You can link one from the home page.").Class("muted"),
            Link("/", Text("Back to your organisations"), navigation: LinkNavigation.Document),
        ]),
    ]);
}

/// <summary>Shows the inviter the invitation's link. The platform can't show it again, because it keeps only a hash.</summary>
public sealed record InvitationIssuedPage(string Name, string Address, string OrganisationPath) : Page
{
    public override string Title => "Invitation created · deydotci";

    protected override Widget Scaffold() => Shell.Frame(null, [
        Shell.Section($"Send this link to {Name}", [
            Text(Address).Class("invitation-link"),
            Text($"It works once, for {Invitation.Lifetime.Days} days. Anyone who has it can join, so send it privately. You can't see it again after you leave this page.").Class("muted"),
            Link(OrganisationPath, Text("Back to the organisation"), navigation: LinkNavigation.Document),
        ]),
    ]);
}

/// <summary>Offers an invitation to whoever opens its link. They accept it under the identity that they sign in with.</summary>
public sealed record InvitationPage(Invitation Invitation, string Path, IdentityAccount? Account, IdentityProviders Providers) : Page
{
    public override string Title => $"Join {Invitation.OrganisationName} · deydotci";

    protected override Widget Scaffold() => Shell.Frame(Account?.DisplayName, [
        Shell.Section($"Join {Invitation.OrganisationName}", [
            Text($"You are invited as {Invitation.DisplayName}."),
            Account is null
                ? SignInLinks.For(Providers.All, Path)
                : Forms.Form($"{Path}/accept", [Forms.Submit("Accept the invitation")], "Accept the invitation"),
        ], Account is null ? "Sign in first. If you already have an account here, use the same sign-in as before." : null),
    ]);
}
