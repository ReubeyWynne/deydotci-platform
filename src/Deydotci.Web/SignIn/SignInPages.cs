using Deydotci.Web.Home;
using Deydotci.Web.Ui;

namespace Deydotci.Web.SignIn;

internal static class SignInLinks
{
    public static Widget For(IEnumerable<ProviderView> providers, string returnTo, string verb = "Sign in with", bool fresh = false) =>
        List(providers, verb, provider => new(provider.Key, returnTo, fresh ? true : null));

    public static Widget For(SignInNeeded needed, string returnTo, string verb = "Sign in with") => For(needed.Providers, returnTo, verb, needed.Fresh);

    public static Widget ToLink(IEnumerable<ProviderView> providers) => List(providers, "Link", provider => new(provider.Key, Link: true));

    public static Widget ToStepUp(SignInNeeded needed, string returnTo) => needed.Providers.Length == 0
        ? Text("None of the providers that are linked to your account can do this.", TextStyle.Muted)
        : For(needed, returnTo, "Sign in again with");

    private static Widget List(IEnumerable<ProviderView> providers, string verb, Func<ProviderView, StartSignIn> route) =>
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 8, children: [.. providers.Select(provider => Shell.Go(route(provider), $"{verb} {provider.Name}"))]);
}

/// <summary>Refuses a sensitive action until the person signs in again, and offers to do that.</summary>
public sealed record StepUpPage(SignInNeeded Needed, string ReturnTo) : Page
{
    public override string Title => "Sign in again · deydotci";
    public override int StatusCode => StatusCodes.Status403Forbidden;

    protected override Widget Scaffold() => Shell.Frame(null, [
        Shell.Section("Sign in again to continue", [
            Text(Needed.Reason),
            SignInLinks.ToStepUp(Needed, ReturnTo),
            Shell.Go(new ShowHome(), "Back to your organisations"),
        ]),
    ]);
}

/// <summary>
/// Shows a provider account that no identity holds. A signed-in person can link it. Anybody else can create an account.
/// </summary>
public sealed record ConfirmSignInPage(UnknownSignIn Unknown) : Page
{
    private const int LongestName = 80;

    public override string Title => "Confirm your sign-in · deydotci";

    private string Provider => Unknown.Provider.Name;

    protected override Widget Scaffold() => Shell.Frame(Unknown.Current?.DisplayName, [Unknown.Current is { } current ? LinkTo(current) : Create()]);

    private Widget Create() => Shell.Section("Create your account", [
        Forms.Post(new CreateAccount(), "Create your account", [
            Forms.Input("register", "Your name", "name", Unknown.Name is { Length: > LongestName } name ? name[..LongestName] : Unknown.Name ?? ""),
            Forms.Hidden("register", "account", Unknown.Account),
            Forms.Submit("Create account"),
        ]),
        Text("If you already have an account here, don't create another. Go back, sign in the way you did before, and then link this provider.", TextStyle.Muted),
        Shell.Go(new ShowHome(), "Back to sign-in"),
    ], $"This is the first time that anyone has signed in with this {Provider} account.");

    private Widget LinkTo(AccountView current) => Shell.Section($"Link {Provider} to your account", [
        Text(Unknown.Name is { Length: > 0 } name ? $"You signed in to {Provider} as {name}." : $"You signed in to {Provider}."),
        Forms.Post(new LinkSignIn(), "Link this sign-in", [
            Forms.Hidden("link", "account", Unknown.Account),
            Forms.Hidden("link", "identity", current.Id),
            Forms.Hidden("link", "provider", Unknown.Provider.Key),
            Forms.Submit("Link this sign-in"),
        ]),
        Shell.Go(new ShowHome(), "Don't link it"),
    ], $"Afterwards, either sign-in opens the account of {current.DisplayName}.");
}

/// <summary>Tells a member what the organisation's sign-in policy still needs, and offers the providers that meet it.</summary>
public sealed record SignInRequiredPage(string Organisation, string Path, SignInNeeded Needed) : Page
{
    public override string Title => $"Sign in to {Organisation} · deydotci";
    public override int StatusCode => StatusCodes.Status403Forbidden;

    protected override Widget Scaffold() => Shell.Frame(null, [
        Shell.Section($"Sign in again to open {Organisation}", [
            Text(Needed.Reason),
            SignInLinks.For(Needed, Path),
            Text("The provider must be linked to your account first. You can link one from the home page.", TextStyle.Muted),
            Shell.Go(new ShowHome(), "Back to your organisations"),
        ]),
    ]);
}
