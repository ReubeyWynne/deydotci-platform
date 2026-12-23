using Deydotci.Web.Ui;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Deydotci.Web.SignIn;

/// <summary>
/// Sends the browser to the identity host, which signs the person in with this provider and returns them to
/// <see cref="ReturnTo"/>. The identity host decides whether the provider exists and whether a link may go ahead.
/// </summary>
[Route("GET /sign-in/{Provider}")]
public sealed partial record StartSignIn(string Provider, string? ReturnTo = null, bool? Fresh = null, bool? Link = null)
{
    internal const string ProviderParameter = "provider", LinkParameter = "link";

    public static IResult Handle(StartSignIn route)
    {
        var properties = new OpenIdConnectChallengeProperties { RedirectUri = LocalPath(route.ReturnTo) };
        properties.SetParameter(ProviderParameter, route.Provider);
        if (route.Link == true) properties.SetParameter(LinkParameter, "true");
        if (route.Fresh == true) properties.Prompt = OpenIdConnectPrompt.Login;
        return Results.Challenge(properties, [OpenIdConnectDefaults.AuthenticationScheme]);
    }

    /// <summary>Returns the path when it stays on this site, and the home page otherwise.</summary>
    public static string LocalPath(string? path) => path is ['/', ..] and not ['/', '/' or '\\', ..] && !path.Any(char.IsControl) ? path : "/";
}

/// <summary>
/// Sends the browser to the identity host's own page, which finds the person's provider. <see cref="Link"/> adds the
/// provider to the account that is signed in.
/// </summary>
[Route("GET /sign-in")]
public sealed partial record ChooseSignIn(string? ReturnTo = null, bool? Link = null)
{
    public static IResult Handle(ChooseSignIn route)
    {
        var properties = new OpenIdConnectChallengeProperties { RedirectUri = StartSignIn.LocalPath(route.ReturnTo) };
        if (route.Link == true) properties.SetParameter(StartSignIn.LinkParameter, "true");
        return Results.Challenge(properties, [OpenIdConnectDefaults.AuthenticationScheme]);
    }
}

[Route("GET /sign-in/failed")]
public sealed partial record SignInFailed
{
    public static Page Handle(SignInFailed route) =>
        new MessagePage("Can't do that", "The sign-in didn't finish. Go back and try again.", StatusCodes.Status400BadRequest);
}

[Route("POST /sign-out")]
public sealed partial record SignOut
{
    public static Task<IResult> Handle(SignOut route, HttpContext http) => Session.EndAsync(http);
}
