using Deydotci.Web.Client;
using Deydotci.Web.Ui;
using Hyper.Generated;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Refit;

namespace Deydotci.Web;

/// <summary>
/// The platform's pages. They reach everything through the HTTP API at one address, so they can move to a host of their
/// own without a change to any page.
/// </summary>
public static class WebSetup
{
    /// <summary>The name of the pages' HTTP client, for a host that changes how it connects.</summary>
    public const string ApiClientName = "platform-api";

    /// <param name="services">The host's services.</param>
    /// <param name="apiAddress">Finds the API's address when the first page needs it.</param>
    /// <param name="verifyTemplates">Compares each compiled template with a normal rendering. It is for development.</param>
    public static void AddPages(this IServiceCollection services, Func<IServiceProvider, Uri> apiAddress, bool verifyTemplates)
    {
        services.AddHyper(options =>
        {
            options.UseHyperUI();
            options.AddCss(Look.Css);
            options.VerifyTemplates = verifyTemplates;
        });
        services.AddHttpContextAccessor();
        services.AddTransient<BrowserCookies>();
        services.AddRefitGeneratedClient<IPlatformApi>(PlatformApiSerializerContext.Default, _ => new() { ExceptionFactory = RefusedException.FromAsync }, ApiClientName)
            .ConfigureHttpClient((provider, client) => client.BaseAddress = apiAddress(provider))
            .AddHttpMessageHandler<BrowserCookies>()
            // The browser's cookies are the only ones. A shared cookie store would mix people's sessions.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { UseCookies = false, AllowAutoRedirect = false, UseProxy = false });
    }

    public static void UsePages(this IApplicationBuilder app)
    {
        app.UseScriptNonces();
        app.UseHyperCsrf();
    }

    public static void MapPages(this WebApplication app)
    {
        app.MapHyperAssets();
        var pages = app.MapGroup("").ExcludeFromDescription();
        pages.AddEndpointFilter(RefusalPages.ShowAsync);
        pages.MapDeydotciWebRoutes();
    }
}
