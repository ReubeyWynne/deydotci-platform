using System.Security.Cryptography.X509Certificates;
using Deydotci.Identity;
using Deydotci.Identity.Accounts;
using Deydotci.Identity.SignIn;
using Deydotci.Identity.Tokens;
using Deydotci.Identity.Ui;
using Deydotci.SessionKeys;
using Deydotci.Theme;
using Hyper.Generated;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using OpenIddict.Abstractions;

var builder = WebApplication.CreateBuilder(args);
var configuration = builder.Configuration;

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(new DevelopmentSignInOption(configuration.GetValue<bool>("Auth:DevelopmentSignIn")));
var web = new WebClient(new Uri(Required("Web:Address")), Required("Web:Secret"));
builder.Services.AddSingleton(web);

builder.Services.AddDbContext<IdentityDatabase>(options => options.UseNpgsql(Required("ConnectionStrings:Identity")).UseOpenIddict());
builder.Services.AddScoped<AccountStore>();
builder.Services.AddSessionKeys(configuration, "deydotci-identity", required: !builder.Environment.IsDevelopment(), keys => keys.PersistKeysToDbContext<IdentityDatabase>());

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = "deydotci.identity";
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.ExpireTimeSpan = TimeSpan.FromHours(12);
    })
    .AddProviders(configuration);
builder.Services.AddAuthorization();

builder.Services.AddOpenIddict()
    .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<IdentityDatabase>())
    .AddServer(options =>
    {
        if (configuration["Issuer"] is { Length: > 0 } issuer) options.SetIssuer(new Uri(issuer));
        options.SetAuthorizationEndpointUris("connect/authorize").SetTokenEndpointUris("connect/token")
            .SetEndSessionEndpointUris("connect/end-session").SetRevocationEndpointUris("connect/revoke");
        // A client sends its request to this host directly, and the browser carries only a reference to it. The request
        // itself would make addresses and the providers' cookies longer than browsers accept, and a person could change it.
        options.SetPushedAuthorizationEndpointUris("connect/request").RequirePushedAuthorizationRequests();
        options.AllowAuthorizationCodeFlow().AllowRefreshTokenFlow().AllowClientCredentialsFlow().RequireProofKeyForCodeExchange();
        options.RegisterScopes(WebClient.ApiScope, WebClient.SignalsScope);
        // The API needs no call to this host for each request, so a token works until it expires. A sign-out or a removed
        // account therefore takes at most this long to reach the API.
        options.SetAccessTokenLifetime(TimeSpan.FromMinutes(5));
        // An idle session ends after a working day, as the session cookie does.
        options.SetRefreshTokenLifetime(TimeSpan.FromHours(12));
        // A short reference instead of the token itself keeps the pages' session cookie small.
        options.UseReferenceRefreshTokens();
        // The API checks the signature. The token holds nothing that its client may not read.
        options.DisableAccessTokenEncryption();
        AddCertificates(options);
        var host = options.UseAspNetCore().EnableAuthorizationEndpointPassthrough().EnableTokenEndpointPassthrough().EnableEndSessionEndpointPassthrough();
        if (builder.Environment.IsDevelopment()) host.DisableTransportSecurityRequirement();
    });

builder.Services.AddHyper(options =>
{
    options.UseDeydotciTheme();
    options.VerifyTemplates = builder.Environment.IsDevelopment();
});

// A proxy that replaces the Host header names the address that the browser used in X-Forwarded-Host. Only a proxy on this
// machine may do that, and only for the public address.
var publicAddress = builder.Configuration["PublicAddress"] is { Length: > 0 } address ? new Uri(address) : null;
if (publicAddress is not null)
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedHost | ForwardedHeaders.XForwardedProto;
        options.AllowedHosts = [publicAddress.Host];
    });

var app = builder.Build();
if (publicAddress is not null) app.UseForwardedHeaders();
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<IdentityDatabase>().Database.MigrateAsync();
    await web.RegisterAsync(scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>(), default);
}
app.Services.CheckSessionKeys();

// No page of this host has a script, so the browser refuses any.
app.Use((http, next) =>
{
    http.Response.Headers.ContentSecurityPolicy = "script-src 'none'; object-src 'none'; base-uri 'none'";
    return next(http);
});
app.UseHyperCsrf();
app.UseAuthentication();
app.UseAuthorization();
TokenEndpoints.Map(app);
app.MapHyperAssets();
app.MapDeydotciThemeAssets();
app.MapGet("/health", () => Results.Ok());
var pages = app.MapGroup("").WithLayout((body, _) => Shell.Layout(body));
pages.AddEndpointFilter(MessagePage.ShowRefusalsAsync);
pages.MapRoutes();
await app.RunAsync();

string Required(string key) => configuration[key] is { Length: > 0 } value ? value : throw new InvalidOperationException($"Set {key}.");

// Tokens are signed with the newest certificate that is valid, and stay valid for every certificate in the list. So a new
// certificate goes into the list before the old one leaves it.
void AddCertificates(OpenIddictServerBuilder options)
{
    if (builder.Environment.IsDevelopment() && !configuration.GetSection("Certificates").Exists())
    {
        options.AddDevelopmentSigningCertificate().AddDevelopmentEncryptionCertificate();
        return;
    }
    foreach (var certificate in Load("Certificates:Signing")) options.AddSigningCertificate(certificate);
    foreach (var certificate in Load("Certificates:Encryption")) options.AddEncryptionCertificate(certificate);
}

X509Certificate2[] Load(string section) => configuration.GetSection(section).Get<string[]>() is { Length: > 0 } paths
    ? [.. paths.Select(path => X509CertificateLoader.LoadPkcs12FromFile(path, configuration["Certificates:Password"]))]
    : throw new InvalidOperationException($"Set {section} to the PKCS #12 files of this host.");

// The tests load three hosts, so this name stays inside its own assembly.
internal partial class Program;
