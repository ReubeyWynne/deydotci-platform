using Deydotci.Web.Home;
using Deydotci.Web.Ui;

namespace Deydotci.Web.SignIn;

internal static class SignInLinks
{
    public static Widget For(IEnumerable<ProviderView> providers, string returnTo, string verb = "Sign in with", bool fresh = false) =>
        List(providers, verb, provider => new(provider.Key, returnTo, fresh ? true : null));

    public static Widget For(SignInNeeded needed, string returnTo, string verb = "Sign in with") => For(needed.Providers, returnTo, verb, needed.Fresh);

    public static Widget ToLink(IEnumerable<ProviderView> providers, string returnTo) => List(providers, "Link", provider => new(provider.Key, returnTo, Link: true));

    public static Widget ToStepUp(SignInNeeded needed, string returnTo) => needed.Providers.Count == 0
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

/// <summary>Tells a member what the organisation's sign-in policy still needs, and offers the providers that meet it.</summary>
public sealed record SignInRequiredPage(string Organisation, string Path, SignInNeeded Needed) : Page
{
    public override string Title => $"Sign in to {Organisation} · deydotci";
    public override int StatusCode => StatusCodes.Status403Forbidden;

    protected override Widget Scaffold() => Shell.Frame(null, [
        Shell.Section($"Sign in again to open {Organisation}", [
            Text(Needed.Reason),
            SignInLinks.For(Needed, Path),
            Text("The provider must be linked to your account first. You can link one from your profile.", TextStyle.Muted),
            Shell.Go(new ShowHome(), "Back to your organisations"),
        ]),
    ]);
}
