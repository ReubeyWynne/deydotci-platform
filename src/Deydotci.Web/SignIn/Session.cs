using System.Globalization;
using Deydotci.Web.Live;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Deydotci.Web.SignIn;

/// <summary>
/// The browser's session with the pages. The identity host signs the person in and issues the tokens. They stay in an
/// encrypted cookie that only this host can read, so the pages need no store of their own. Copies of the host must
/// share their session keys.
/// </summary>
internal static class Session
{
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(30);

    /// <summary>An idle session ends after a working day, as its refresh token does.</summary>
    private static readonly TimeSpan LongestIdle = TimeSpan.FromHours(12);

    /// <summary>How exactly the cookie knows when the person was last active. A shorter time would rewrite it more often.</summary>
    private static readonly TimeSpan ActivityStep = TimeSpan.FromMinutes(5);

    private const string LastActive = "last_active";

    public static void AddSession(this IServiceCollection services, IConfiguration configuration, bool development)
    {
        string Required(string key) => configuration[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"Set {key}.");
        services.AddAuthorization();
        services.AddSingleton<IdentityClient>();
        services.AddSingleton<TokenRenewals>();
        services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
        }).AddCookie(options =>
        {
            options.Cookie.Name = "deydotci";
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = LongestIdle;
            options.Events.OnValidatePrincipal = async context =>
            {
                if (NoteActivity(context)) await RenewAsync(context);
                else await RejectAsync(context);
            };
        }).AddOpenIdConnect(options =>
        {
            options.Authority = Required("Identity:Issuer");
            if (configuration["Identity:MetadataAddress"] is { Length: > 0 } metadata) options.MetadataAddress = metadata;
            options.RequireHttpsMetadata = !development;
            options.ClientId = "deydotci-web";
            options.ClientSecret = Required("Identity:Secret");
            options.CallbackPath = "/signed-in";
            options.SignedOutCallbackPath = "/signed-out";
            options.SignedOutRedirectUri = "/";
            options.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Require;
            options.ResponseType = OpenIdConnectResponseType.Code;
            // A query response is a plain GET, so the handler's cookies can stay SameSite=Lax and work over HTTP locally.
            options.ResponseMode = OpenIdConnectResponseMode.Query;
            options.CorrelationCookie.SameSite = options.NonceCookie.SameSite = SameSiteMode.Lax;
            options.CorrelationCookie.SecurePolicy = options.NonceCookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.MapInboundClaims = false;
            options.SaveTokens = true;
            options.Scope.Clear();
            foreach (var scope in new[] { "openid", "offline_access", "platform" }) options.Scope.Add(scope);
            options.Events.OnRedirectToIdentityProvider = context =>
            {
                SendBrowserTo(options.Authority!, context.ProtocolMessage);
                // What StartSignIn asks for: one provider, and whether to link it.
                foreach (var name in new[] { StartSignIn.ProviderParameter, StartSignIn.LinkParameter })
                    if (context.Properties.GetParameter<string>(name) is { } value) context.ProtocolMessage.SetParameter(name, value);
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToIdentityProviderForSignOut = context =>
            {
                SendBrowserTo(options.Authority!, context.ProtocolMessage);
                return Task.CompletedTask;
            };
            options.Events.OnRemoteFailure = context =>
            {
                context.HandleResponse();
                context.Response.Redirect(new SignInFailed().Url);
                return Task.CompletedTask;
            };
        });
    }

    /// <summary>
    /// The browser always uses the issuer's public address. The metadata can name an internal one, when this host reads it
    /// through one.
    /// </summary>
    private static void SendBrowserTo(string issuer, OpenIdConnectMessage message) =>
        message.IssuerAddress = new Uri(new Uri(issuer), new Uri(message.IssuerAddress).PathAndQuery).ToString();

    /// <summary>
    /// Returns false once the person has been idle for too long. The streams of an open page renew the session every few
    /// minutes, so the cookie's own expiry can't show that. The cookie therefore keeps the time of the last other request.
    /// </summary>
    private static bool NoteActivity(CookieValidatePrincipalContext context)
    {
        var now = context.HttpContext.RequestServices.GetRequiredService<TimeProvider>().GetUtcNow();
        var known = DateTimeOffset.TryParse(context.Properties.GetString(LastActive), CultureInfo.InvariantCulture, out var last);
        if (known && now - last >= LongestIdle) return false;
        if (known && (now - last < ActivityStep || context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<LiveStreamAttribute>() is not null)) return true;
        context.Properties.SetString(LastActive, now.ToString("o", CultureInfo.InvariantCulture));
        context.ShouldRenew = true;
        return true;
    }

    private static Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        return context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
    }

    /// <summary>
    /// Renews the access token shortly before it expires. When the identity host refuses, the session is over. When it
    /// doesn't answer, the session stays, and the old token works until it expires.
    /// </summary>
    private static async Task RenewAsync(CookieValidatePrincipalContext context)
    {
        var services = context.HttpContext.RequestServices;
        if (DateTimeOffset.TryParse(context.Properties.GetTokenValue("expires_at"), CultureInfo.InvariantCulture, out var expires)
            && services.GetRequiredService<TimeProvider>().GetUtcNow() < expires - Margin) return;
        try
        {
            var tokens = context.Properties.GetTokenValue("refresh_token") is { } refresh
                ? await services.GetRequiredService<TokenRenewals>().RenewAsync(refresh, context.HttpContext.RequestAborted) : null;
            if (tokens is null)
            {
                await RejectAsync(context);
                return;
            }
            context.Properties.UpdateTokenValue("access_token", tokens.AccessToken);
            if (tokens.RefreshToken is { } next) context.Properties.UpdateTokenValue("refresh_token", next);
            if (tokens.IdToken is { } id) context.Properties.UpdateTokenValue("id_token", id);
            context.Properties.UpdateTokenValue("expires_at", tokens.ExpiresAt.ToString("o", CultureInfo.InvariantCulture));
            context.ShouldRenew = true;
        }
        catch (Exception ex) when (IsOutage(ex, context.HttpContext))
        {
            services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Session)).LogWarning(ex, "The identity host didn't renew a token.");
        }
    }

    /// <summary>
    /// Ends the session here and at the identity host, and revokes the refresh token, so that a copied cookie can't renew
    /// itself. The person's session at their provider stays open.
    /// </summary>
    public static async Task<IResult> EndAsync(HttpContext http)
    {
        if (await http.GetTokenAsync("refresh_token") is { } refresh)
        {
            try
            {
                using var answer = await http.RequestServices.GetRequiredService<IdentityClient>().PostAsync(endpoints => endpoints.RevocationEndpoint,
                    new() { ["token"] = refresh, ["token_type_hint"] = "refresh_token" }, http.RequestAborted);
                answer.EnsureSuccessStatusCode();
            }
            catch (Exception ex) when (IsOutage(ex, http))
            {
                // Signing out of this browser matters more than the revocation. The browser can still sign out here.
                http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(Session)).LogWarning(ex, "The identity host didn't revoke a token.");
                await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return Results.Redirect("/");
            }
        }
        return Results.SignOut(new AuthenticationProperties { RedirectUri = "/" }, [CookieAuthenticationDefaults.AuthenticationScheme, OpenIdConnectDefaults.AuthenticationScheme]);
    }

    private static bool IsOutage(Exception ex, HttpContext http) =>
        ex is HttpRequestException or InvalidOperationException || ex is OperationCanceledException && !http.RequestAborted.IsCancellationRequested;
}
