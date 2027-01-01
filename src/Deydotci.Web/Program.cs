using Deydotci.SessionKeys;
using Deydotci.Theme;
using Deydotci.Web.Client;
using Deydotci.Web.Lab;
using Deydotci.Web.Live;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;
using Hyper.Generated;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Refit;

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseKestrelHttpsConfiguration();
var development = builder.Environment.IsDevelopment();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSession(builder.Configuration, development);
// This host has no database, so a folder holds its keys. Copies of the host share the folder.
builder.Services.AddSessionKeys(builder.Configuration, "deydotci-web", required: !development, keys => keys.PersistKeysToFileSystem(
    new(builder.Configuration["SessionKeys:Folder"] is { Length: > 0 } folder ? folder : throw new InvalidOperationException("Set SessionKeys:Folder."))));
builder.Services.AddHyper(options =>
{
    options.UseDeydotciTheme();
    options.Theme = options.Theme.Include(StyleContract.Adjacent("deydotci.web", new ThemeData(), typeof(Shell)));
    options.AddJsonTypes(LiveSignals.Default);
    // Compares each compiled template with a normal rendering.
    options.VerifyTemplates = development;
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<AccessTokens>();
var api = new Uri(builder.Configuration["Api:Address"] ?? throw new InvalidOperationException("Set Api:Address."));
builder.Services.AddRefitGeneratedClient<IPlatformApi>(PlatformApiSerializerContext.Default, _ => new() { ExceptionFactory = RefusedException.FromAsync }, "platform-api")
    .ConfigureHttpClient(client => client.BaseAddress = api)
    .AddHttpMessageHandler<AccessTokens>()
    .ConfigurePrimaryHttpMessageHandler(ToApi);
// One stream for the whole host carries the change signals.
builder.Services.AddHttpClient(Changes.Client, client => (client.BaseAddress, client.Timeout) = (api, Timeout.InfiniteTimeSpan)).ConfigurePrimaryHttpMessageHandler(ToApi);
builder.Services.AddSingleton<Changes>();
builder.Services.AddHostedService(host => host.GetRequiredService<Changes>());
builder.Services.AddSingleton<ViewerReads>();
builder.Services.AddSingleton<LiveStream>();
builder.Services.AddLiveSessions();
if (development) builder.Services.AddSessionLab();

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
app.Services.CheckSessionKeys();
app.UseScriptNonces();
app.UseHyperCsrf();
app.UseAuthentication();
app.UseAuthorization();
app.MapHyperAssets();
app.MapDeydotciThemeAssets();
app.MapGet("/health", () => Results.Ok());
var pages = app.MapGroup("").WithLayout(Shell.Layout);
pages.AddEndpointFilter(RefusalPages.ShowAsync);
pages.MapRoutes();
if (development) pages.MapRoutes(ShowSessionLab.Group);
app.Run();

// The API sets no cookie. A shared cookie store would mix people's requests if it ever did.
static HttpMessageHandler ToApi() => new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, UseProxy = false };

// The tests load three hosts, so this name stays inside its own assembly.
internal partial class Program;
