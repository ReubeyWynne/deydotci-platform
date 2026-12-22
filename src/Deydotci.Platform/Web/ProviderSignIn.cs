using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Deydotci.Platform.Web;

/// <summary>One provider's settings, from <c>Auth:Providers:{key}</c>.</summary>
public sealed class ProviderSettings
{
    public string Name { get; set; } = "";
    public string Authority { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";

    /// <summary>Where the host reads the provider's metadata, when it can't reach the address that browsers use.</summary>
    public string? MetadataAddress { get; set; }

    /// <summary>Turn this off only for a provider on the developer's own machine.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;
}

/// <summary>A verified sign-in at a provider that isn't yet, or not yet again, a session of the platform.</summary>
public sealed record VerifiedSignIn(ProviderAccount Account, string? Name, DateTimeOffset? At, string ReturnTo, IdentityId? LinkTo)
{
    public SessionAuthentication Authentication => new(Account.Provider, At);
}

/// <summary>
/// Signs people in through each registered OpenID Connect provider. The provider's answer first goes into a cookie of
/// its own that lasts ten minutes. <see cref="SignInEndpoints"/> then decides whether it opens a session.
/// </summary>
public static partial class ProviderSignIn
{
    /// <summary>The short-lived cookie between the provider's answer and the platform's own session.</summary>
    public const string PendingScheme = "deydotci.pending";

    private const string Issuer = "issuer", Provider = "provider", ReturnTo = "return", LinkTo = "link";

    public static string SchemeOf(string provider) => "oidc-" + provider;

    public static AuthenticationBuilder AddProviders(this AuthenticationBuilder authentication, IConfiguration configuration)
    {
        var settings = configuration.GetSection("Auth:Providers").GetChildren()
            .Select(section => (section.Key, Value: section.Get<ProviderSettings>() ?? new())).ToArray();
        authentication.Services.AddSingleton(new IdentityProviders(settings.Select(s => new IdentityProvider(s.Key, s.Value.Name))));
        authentication.AddCookie(PendingScheme, options =>
        {
            options.Cookie.Name = PendingScheme;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
            options.SlidingExpiration = false;
        });
        foreach (var (key, provider) in settings)
        {
            // The last four are the platform's own paths under /sign-in.
            if (!KeyPattern().IsMatch(key) || key is SessionCookie.DevelopmentProvider or "complete" or "failed" or "link" or "register")
                throw new InvalidOperationException($"'{key}' can't be a provider key. Use lower-case letters, digits and hyphens, and avoid the platform's own words.");
            if (provider is { Name: "" } or { Authority: "" } or { ClientId: "" })
                throw new InvalidOperationException($"The provider '{key}' needs a Name, an Authority and a ClientId.");
            authentication.AddOpenIdConnect(SchemeOf(key), provider.Name, options => Configure(options, key, provider));
        }
        return authentication;
    }

    private static void Configure(OpenIdConnectOptions options, string key, ProviderSettings provider)
    {
        options.SignInScheme = PendingScheme;
        options.Authority = provider.Authority;
        if (provider.MetadataAddress is { Length: > 0 } metadata) options.MetadataAddress = metadata;
        options.RequireHttpsMetadata = provider.RequireHttpsMetadata;
        options.ClientId = provider.ClientId;
        options.ClientSecret = provider.ClientSecret;
        options.CallbackPath = $"/signin-oidc/{key}";
        options.ResponseType = OpenIdConnectResponseType.Code;
        // A query response is a plain GET, so the handler's cookies can stay SameSite=Lax and work over HTTP locally.
        options.ResponseMode = OpenIdConnectResponseMode.Query;
        options.CorrelationCookie.SameSite = SameSiteMode.Lax;
        options.CorrelationCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.NonceCookie.SameSite = SameSiteMode.Lax;
        options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        options.MapInboundClaims = false;
        // The platform never asks for an email address, so no code can match accounts on one.
        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.Events.OnTokenValidated = context =>
        {
            // Keep the validated issuer, and drop every claim that the platform doesn't use.
            context.Properties!.Items[Issuer] = context.SecurityToken.Issuer;
            context.Properties.Items[Provider] = key;
            var kept = context.Principal!.Claims.Where(claim => claim.Type is "sub" or "name" or "auth_time");
            context.Principal = new ClaimsPrincipal(new ClaimsIdentity(kept, context.Scheme.Name));
            return Task.CompletedTask;
        };
        options.Events.OnRemoteFailure = context =>
        {
            context.HandleResponse();
            context.Response.Redirect("/sign-in/failed");
            return Task.CompletedTask;
        };
    }

    /// <summary>
    /// Sends the browser to a provider. <paramref name="fresh"/> asks the provider to authenticate the person again,
    /// instead of reusing its own session. A link always asks, so that the person sees which account they link.
    /// </summary>
    public static IResult Challenge(string provider, string? returnTo, bool fresh, IdentityId? linkTo)
    {
        var properties = new OpenIdConnectChallengeProperties { RedirectUri = "/sign-in/complete" };
        properties.Items[ReturnTo] = LocalPath(returnTo);
        if (linkTo is { } identity) properties.Items[LinkTo] = identity.Value.ToString("N");
        if (fresh || linkTo is not null)
        {
            properties.Prompt = OpenIdConnectPrompt.Login;
            // A provider must state the time of the sign-in when a request limits its age.
            properties.MaxAge = TimeSpan.Zero;
        }
        return Results.Challenge(properties, [SchemeOf(provider)]);
    }

    /// <summary>Reads the provider's answer from the pending cookie, or nothing when there is none or it has expired.</summary>
    public static async Task<VerifiedSignIn?> PendingAsync(HttpContext http, DateTimeOffset now)
    {
        var result = await http.AuthenticateAsync(PendingScheme);
        if (!result.Succeeded || result.Properties is not { } properties) return null;
        if (result.Principal.FindFirstValue("sub") is not { Length: > 0 } subject) return null;
        if (properties.GetString(Issuer) is not { Length: > 0 } issuer || properties.GetString(Provider) is not { } provider) return null;
        DateTimeOffset? at = long.TryParse(result.Principal.FindFirstValue("auth_time"), CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        // A provider's clock may run ahead. A time in the future would otherwise extend the sign-in's age limit.
        if (at > now) at = now;
        IdentityId? link = Guid.TryParseExact(properties.GetString(LinkTo), "N", out var id) ? new IdentityId(id) : null;
        return new(new(provider, issuer, subject), result.Principal.FindFirstValue("name"), at, LocalPath(properties.GetString(ReturnTo)), link);
    }

    public static Task ForgetPendingAsync(HttpContext http) => http.SignOutAsync(PendingScheme);

    /// <summary>Returns the path when it stays on this site, and the home page otherwise.</summary>
    public static string LocalPath(string? path) =>
        path is ['/', ..] and not ['/', '/' or '\\', ..] && !path.Any(char.IsControl) ? path : "/";

    [GeneratedRegex("^[a-z0-9-]+$")]
    private static partial Regex KeyPattern();
}
