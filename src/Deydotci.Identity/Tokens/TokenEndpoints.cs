using System.Collections.Immutable;
using System.Security.Claims;
using Deydotci.Identity.Accounts;
using Deydotci.Identity.SignIn;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.WebUtilities;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Deydotci.Identity.Tokens;

/// <summary>
/// The OpenID Connect endpoints. OpenIddict checks every request and writes every token. This decides who the person is
/// and which claims a token carries.
/// </summary>
/// <remarks>
/// An access token says who the person is and how they signed in. It carries no permission and no membership, because the
/// API reads those for each request.
/// </remarks>
public static class TokenEndpoints
{
    private const string Scheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    private const string Visited = "visited";

    /// <summary>The keys of the providers that are linked to the account. Only a step-up needs them, to offer the right ones.</summary>
    public const string LinkedClaim = "linked_providers";

    public static void Map(IEndpointRouteBuilder app)
    {
        app.MapGet("/connect/authorize", AuthoriseAsync);
        app.MapPost("/connect/token", ExchangeAsync);
        // The cast keeps the result. A method that takes only the context would otherwise become a RequestDelegate.
        app.MapGet("/connect/end-session", (Delegate)EndSessionAsync);
    }

    /// <summary>
    /// Answers with a code when the browser has a session here. Without one, the person finds their provider first. A client
    /// can ask for one provider, a new sign-in or a link with <c>provider</c>, <c>prompt=login</c> and <c>link</c>. The person
    /// then visits the provider, and returns to the same request with a mark that the visit is over. Nothing depends on the
    /// mark: the token states when each sign-in happened.
    /// </summary>
    private static async Task<IResult> AuthoriseAsync(HttpContext http, AccountStore accounts, CancellationToken cancellation)
    {
        var request = http.GetOpenIddictServerRequest() ?? throw new InvalidOperationException("OpenIddict didn't read this request.");
        var visited = http.Request.Query.ContainsKey(Visited);
        var fresh = !visited && request.HasPromptValue(PromptValues.Login);
        var back = QueryHelpers.AddQueryString(http.Request.Path + http.Request.QueryString, visited ? [] : new Dictionary<string, string?> { [Visited] = "true" });
        var link = !visited && (string?)request["link"] == "true";
        if (!visited && (string?)request["provider"] is { Length: > 0 } provider)
            return Results.LocalRedirect(new StartSignIn(provider, back, fresh ? true : null, link ? true : null).Url);

        var account = await accounts.FindAsync(Session.AccountOf(http.User), cancellation);
        if (account is null || fresh || link)
            return request.HasPromptValue(PromptValues.None) ? Refuse(Errors.LoginRequired, "The person isn't signed in.")
                : Results.LocalRedirect(new ChooseSignIn(back, fresh ? true : null, link ? true : null).Url);
        var principal = await PrincipalAsync(new ClaimsIdentity(), account, Session.SignInsOf(http.User), accounts, cancellation);
        // The scope for signals belongs to the client's own token.
        principal.SetScopes(request.GetScopes().Remove(WebClient.SignalsScope));
        principal.SetResources(WebClient.ApiAudience);
        return Results.SignIn(principal, authenticationScheme: Scheme);
    }

    /// <summary>
    /// Exchanges a code or a refresh token. It reads the account again, so that a renewed token has the current name and
    /// links. The sign-ins stay as they were, because a renewal proves nothing about the person.
    /// </summary>
    private static async Task<IResult> ExchangeAsync(HttpContext http, AccountStore accounts, CancellationToken cancellation)
    {
        if (http.GetOpenIddictServerRequest() is { } request && request.IsClientCredentialsGrantType()) return SignInClient(request.ClientId!);
        var stored = (await http.AuthenticateAsync(Scheme)).Principal ?? throw new InvalidOperationException("OpenIddict accepted a request without a token.");
        return await accounts.FindAsync(Session.AccountOf(stored), cancellation) is { } account
            ? Results.SignIn(await PrincipalAsync((ClaimsIdentity)stored.Identity!, account, Session.SignInsOf(stored), accounts, cancellation), authenticationScheme: Scheme)
            : Refuse(Errors.InvalidGrant, "The account doesn't exist any more.");
    }

    /// <summary>
    /// A token for the client itself. OpenIddict has checked its secret. The token names no account, so the API refuses it
    /// wherever it needs a person.
    /// </summary>
    private static IResult SignInClient(string client)
    {
        var identity = new ClaimsIdentity("deydotci", Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, client);
        identity.SetScopes(WebClient.SignalsScope);
        identity.SetResources(WebClient.ApiAudience);
        identity.SetDestinations(_ => [Destinations.AccessToken]);
        return Results.SignIn(new(identity), authenticationScheme: Scheme);
    }

    /// <summary>
    /// Ends the session here, and returns to the client. It needs the ID token that the client received, so that another
    /// site can't sign people out with a link.
    /// </summary>
    private static async Task<IResult> EndSessionAsync(HttpContext http)
    {
        var hint = (await http.AuthenticateAsync(Scheme)).Principal;
        if (hint is not null && Session.AccountOf(hint) == Session.AccountOf(http.User)) await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [Scheme]);
    }

    private static async Task<ClaimsPrincipal> PrincipalAsync(ClaimsIdentity basis, Account account, CompletedSignIn[] signIns, AccountStore accounts, CancellationToken cancellation)
    {
        var identity = new ClaimsIdentity(basis.Claims, "deydotci", Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, account.Id.ToString("N"))
            .SetClaim(Claims.Name, account.DisplayName)
            .SetClaims(Session.SignInsClaim, [.. signIns.Select(sign => sign.ToString())])
            .SetClaims(LinkedClaim, ImmutableArray.Create(await accounts.LinkedAsync(account.Id, cancellation)));
        identity.SetDestinations(claim => claim.Type is Claims.Name ? [Destinations.AccessToken, Destinations.IdentityToken] : [Destinations.AccessToken]);
        return new(identity);
    }

    private static IResult Refuse(string error, string description) => Results.Forbid(new AuthenticationProperties(new Dictionary<string, string?>
    {
        [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
        [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
    }), [Scheme]);
}
