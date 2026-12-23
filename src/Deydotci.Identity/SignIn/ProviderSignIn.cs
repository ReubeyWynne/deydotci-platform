using System.Globalization;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Deydotci.Identity.Accounts;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Deydotci.Identity.SignIn;

/// <summary>One provider's settings, from <c>Auth:Providers:{key}</c>.</summary>
public sealed class ProviderSettings
{
    public string Name { get; set; } = "";
    public string Authority { get; set; } = "";
    public string ClientId { get; set; } = "";
    public string ClientSecret { get; set; } = "";

    /// <summary>The domains of its people's work email addresses. A visitor types an address, and its domain leads here.</summary>
    public string[] Domains { get; set; } = [];

    /// <summary>Where the host reads the provider's metadata, when it can't reach the address that browsers use.</summary>
    public string? MetadataAddress { get; set; }

    /// <summary>Turn this off only for a provider on the developer's own machine.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;
}

/// <summary>One OpenID Connect provider that this host trusts. <see cref="Key"/> is stable: addresses, tokens and organisations' policies refer to it.</summary>
/// <remarks>Each one belongs to a customer, so no page lists them to a visitor.</remarks>
public sealed record Provider(string Key, string Name, IReadOnlyList<string> Domains)
{
    /// <summary>Whether the provider signs in the people of this email address. A subdomain needs an entry of its own.</summary>
    public bool Serves(string email) => email.Trim().Split('@') is [{ Length: > 0 }, var domain] && Domains.Contains(domain, StringComparer.OrdinalIgnoreCase);
}

/// <summary>The registered providers. The host reads them from configuration at start-up.</summary>
public sealed class Providers(IEnumerable<Provider> providers)
{
    public IReadOnlyList<Provider> All { get; } = [.. providers];

    /// <summary>The provider for a work email address. Only its domain matters, and the host stores no part of it.</summary>
    public Provider? ForEmail(string email) => All.FirstOrDefault(provider => provider.Serves(email));

    public Provider Find(string key) => All.FirstOrDefault(provider => provider.Key == key)
        ?? throw new RefusedException(StatusCodes.Status404NotFound, "Nobody can sign in with this provider.");
}

/// <summary>A verified sign-in at a provider that isn't yet, or not yet again, a session here.</summary>
public sealed record VerifiedSignIn(ProviderAccount Account, string? Name, DateTimeOffset? At, string ReturnTo, Guid? LinkTo)
{
    public CompletedSignIn SignIn => new(Account.Provider, At);

    /// <summary>Identifies the provider account in a form, so that a submitted form can't confirm another one.</summary>
    public string Key => Account.Key.ToString("N");
}

/// <summary>
/// Signs people in through each registered OpenID Connect provider. The provider's answer first goes into a cookie of
/// its own that lasts ten minutes. <see cref="CompleteSignIn"/> then decides whether it opens a session.
/// </summary>
public static partial class ProviderSignIn
{
    /// <summary>The short-lived cookie between the provider's answer and this host's own session.</summary>
    public const string PendingScheme = "deydotci.identity.pending";

    private const string Issuer = "issuer", ProviderKey = "provider", ReturnTo = "return", LinkTo = "link";

    public static string SchemeOf(string provider) => "oidc-" + provider;

    public static AuthenticationBuilder AddProviders(this AuthenticationBuilder authentication, IConfiguration configuration)
    {
        var settings = configuration.GetSection("Auth:Providers").GetChildren()
            .Select(section => (section.Key, Value: section.Get<ProviderSettings>() ?? new())).ToArray();
        var shared = settings.SelectMany(s => s.Value.Domains).GroupBy(domain => domain, StringComparer.OrdinalIgnoreCase).FirstOrDefault(domain => domain.Count() > 1);
        if (shared is not null) throw new InvalidOperationException($"The domain '{shared.Key}' can lead to only one provider.");
        authentication.Services.AddSingleton(new Providers(settings.Select(s => new Provider(s.Key, s.Value.Name, s.Value.Domains))));
        authentication.AddCookie(PendingScheme, options =>
        {
            options.Cookie.Name = PendingScheme;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(10);
            options.SlidingExpiration = false;
        });
        foreach (var (key, provider) in settings)
        {
            // These are this host's own paths under /sign-in.
            if (!KeyPattern().IsMatch(key) || key is CompletedSignIn.Development or "complete" or "failed" or "find" or "link" or "register")
                throw new InvalidOperationException($"'{key}' can't be a provider key. Use lower-case letters, digits and hyphens, and avoid this host's own words.");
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
        // This host never asks for an email address, so no code can match accounts on one.
        options.Scope.Clear();
        options.Scope.Add("openid");
        options.Scope.Add("profile");
        options.Events.OnTokenValidated = context =>
        {
            // Keep the validated issuer, and drop every claim that nothing uses.
            context.Properties!.Items[Issuer] = context.SecurityToken.Issuer;
            context.Properties.Items[ProviderKey] = key;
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
    public static IResult Challenge(string provider, string? returnTo, bool fresh, Guid? linkTo)
    {
        var properties = new OpenIdConnectChallengeProperties { RedirectUri = "/sign-in/complete" };
        properties.Items[ReturnTo] = LocalPath(returnTo);
        if (linkTo is { } account) properties.Items[LinkTo] = account.ToString("N");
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
        if (properties.GetString(Issuer) is not { Length: > 0 } issuer || properties.GetString(ProviderKey) is not { } provider) return null;
        DateTimeOffset? at = long.TryParse(result.Principal.FindFirstValue("auth_time"), CultureInfo.InvariantCulture, out var seconds)
            ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null;
        // A provider's clock may run ahead. A time in the future would otherwise extend the sign-in's age limit.
        if (at > now) at = now;
        Guid? link = Guid.TryParseExact(properties.GetString(LinkTo), "N", out var id) ? id : null;
        return new(new(provider, issuer, subject), result.Principal.FindFirstValue("name"), at, LocalPath(properties.GetString(ReturnTo)), link);
    }

    public static Task ForgetPendingAsync(HttpContext http) => http.SignOutAsync(PendingScheme);

    /// <summary>Returns the path when it stays on this site, and the home page otherwise.</summary>
    public static string LocalPath(string? path) =>
        path is ['/', ..] and not ['/', '/' or '\\', ..] && !path.Any(char.IsControl) ? path : "/";

    [GeneratedRegex("^[a-z0-9-]+$")]
    private static partial Regex KeyPattern();
}
