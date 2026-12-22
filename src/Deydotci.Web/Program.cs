using Deydotci.Web.Client;
using Deydotci.Web.SignIn;
using Deydotci.Web.Ui;
using Hyper.Generated;
using Refit;

var builder = WebApplication.CreateSlimBuilder(args);
builder.WebHost.UseKestrelHttpsConfiguration();
var development = builder.Environment.IsDevelopment();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSession(builder.Configuration, development);
builder.Services.AddHyper(options =>
{
    options.UseHyperUI();
    options.AddCss(Look.Css);
    // Compares each compiled template with a normal rendering.
    options.VerifyTemplates = development;
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<AccessTokens>();
var api = new Uri(builder.Configuration["Api:Address"] ?? throw new InvalidOperationException("Set Api:Address."));
builder.Services.AddRefitGeneratedClient<IPlatformApi>(PlatformApiSerializerContext.Default, _ => new() { ExceptionFactory = RefusedException.FromAsync }, "platform-api")
    .ConfigureHttpClient(client => client.BaseAddress = api)
    .AddHttpMessageHandler<AccessTokens>()
    // The API sets no cookie. A shared cookie store would mix people's requests if it ever did.
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, UseProxy = false });

var app = builder.Build();
app.UseScriptNonces();
app.UseHyperCsrf();
app.UseAuthentication();
app.UseAuthorization();
app.MapHyperAssets();
app.MapGet("/health", () => Results.Ok());
var pages = app.MapGroup("");
pages.AddEndpointFilter(RefusalPages.ShowAsync);
pages.MapRoutes();
app.Run();

// The tests load three hosts, so this name stays inside its own assembly.
internal partial class Program;
