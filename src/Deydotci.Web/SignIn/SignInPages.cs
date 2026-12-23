using Deydotci.Web.Home;
using Deydotci.Web.Ui;

namespace Deydotci.Web.SignIn;

internal static class SignInLinks
{
    /// <summary>Offers these providers to a visitor, or again to somebody whose account has them.</summary>
    public static Widget For(IEnumerable<ProviderView> providers, string returnTo, string verb = "Sign in with", bool fresh = false) =>
        List(providers, verb, provider => new(provider.Key, returnTo, fresh ? true : null));

    /// <summary>Offers what a signed-in member needs. They link a provider that isn't on their account yet, and then return.</summary>
    public static Widget ToMeet(SignInNeeded needed, string returnTo) => Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 8, children: [
        For(needed.Providers.Where(provider => provider.Linked), returnTo, fresh: needed.Fresh),
        List(needed.Providers.Where(provider => !provider.Linked), "Link", provider => new(provider.Key, returnTo, Link: true)),
    ]);

    public static Widget ToStepUp(SignInNeeded needed, string returnTo) => needed.Providers.Count == 0
        ? Text("None of the providers that are linked to your account can do this.", TextStyle.Muted)
        : For(needed.Providers, returnTo, "Sign in again with", needed.Fresh);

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
            SignInLinks.ToMeet(Needed, Path),
            Shell.Go(new ShowHome(), "Back to your organisations"),
        ]),
    ]);
}
