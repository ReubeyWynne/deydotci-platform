using Deydotci.Web.Client;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Deydotci.Platform.Api;

internal static class PagesOnTestServer
{
    /// <summary>
    /// Sends the pages' API requests to the test server itself, because that server listens on no port. The requests
    /// still go through the whole pipeline.
    /// </summary>
    public static IWebHostBuilder WithPagesOnTestServer(this IWebHostBuilder builder) =>
        builder.UseSetting("Api:Address", "http://localhost").ConfigureTestServices(services => services.AddHttpClient(nameof(PlatformApi))
            .ConfigurePrimaryHttpMessageHandler(provider => ((TestServer)provider.GetRequiredService<IServer>()).CreateHandler()));
}
