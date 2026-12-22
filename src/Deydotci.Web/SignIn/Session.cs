using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Deydotci.Web.SignIn;

/// <summary>
/// The browser's session with the pages. The identity host signs the person in and issues the tokens. They stay in an
/// encrypted cookie that only this host can read, so the pages need no store of their own and any copy of the host can
/// serve any request.
/// </summary>
internal static class Session
{
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(30);

    public static void AddSession(this IServiceCollection services, IConfiguration configuration, bool development)
    {
        string Required(string key) => configuration[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"Set {key}.");
        services.AddAuthorization();
        services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = OpenIdConnectDefaults.AuthenticationScheme;
        }).AddCookie(options =>
        {
            options.Cookie.Name = "deydotci";
            options.Cookie.SameSite = SameSiteMode.Lax;
            // An idle session ends after a working day, as its refresh token does.
            options.ExpireTimeSpan = TimeSpan.FromHours(12);
            options.Events.OnValidatePrincipal = RenewAsync;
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
    /// Renews the access token shortly before it expires. Requests that arrive together may each renew it, which the
    /// identity host allows for a few seconds. When the identity host refuses, the session is over. When it doesn't answer,
    /// the session stays, and the old token works until it expires.
    /// </summary>
    private static async Task RenewAsync(CookieValidatePrincipalContext context)
    {
        var services = context.HttpContext.RequestServices;
        if (DateTimeOffset.TryParse(context.Properties.GetTokenValue("expires_at"), CultureInfo.InvariantCulture, out var expires)
            && services.GetRequiredService<TimeProvider>().GetUtcNow() < expires - Margin) return;
        try
        {
            using var answer = context.Properties.GetTokenValue("refresh_token") is not { } refresh ? null
                : await PostAsync(services, configuration => configuration.TokenEndpoint, new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh }, context.HttpContext.RequestAborted);
            if (answer is null || answer.StatusCode == System.Net.HttpStatusCode.BadRequest)
            {
                context.RejectPrincipal();
                await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                return;
            }
            if (!answer.IsSuccessStatusCode) return;
            using var tokens = await JsonDocument.ParseAsync(await answer.Content.ReadAsStreamAsync(context.HttpContext.RequestAborted));
            string? Value(string name) => tokens.RootElement.TryGetProperty(name, out var value) ? value.GetString() : null;
            context.Properties.UpdateTokenValue("access_token", Value("access_token")!);
            if (Value("refresh_token") is { } next) context.Properties.UpdateTokenValue("refresh_token", next);
            if (Value("id_token") is { } id) context.Properties.UpdateTokenValue("id_token", id);
            context.Properties.UpdateTokenValue("expires_at", services.GetRequiredService<TimeProvider>().GetUtcNow()
                .AddSeconds(tokens.RootElement.GetProperty("expires_in").GetInt32()).ToString("o", CultureInfo.InvariantCulture));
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
                using var answer = await PostAsync(http.RequestServices, configuration => configuration.RevocationEndpoint,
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

    private static async Task<HttpResponseMessage> PostAsync(IServiceProvider services, Func<OpenIdConnectConfiguration, string?> endpoint, Dictionary<string, string> form, CancellationToken cancellation)
    {
        var options = services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(OpenIdConnectDefaults.AuthenticationScheme);
        var configuration = await options.ConfigurationManager!.GetConfigurationAsync(cancellation);
        form["client_id"] = options.ClientId!;
        form["client_secret"] = options.ClientSecret!;
        return await options.Backchannel.PostAsync(endpoint(configuration) ?? throw new NotSupportedException("The identity host doesn't name this endpoint."),
            new FormUrlEncodedContent(form), cancellation);
    }
}
