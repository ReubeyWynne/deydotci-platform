using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Deydotci.Web.SignIn;

/// <summary>Sends requests from this host itself to the identity host, with this host's own secret.</summary>
internal sealed class IdentityClient(IOptionsMonitor<OpenIdConnectOptions> settings)
{
    public async Task<HttpResponseMessage> PostAsync(Func<OpenIdConnectConfiguration, string?> endpoint, Dictionary<string, string> form, CancellationToken cancellation)
    {
        var options = settings.Get(OpenIdConnectDefaults.AuthenticationScheme);
        var endpoints = await options.ConfigurationManager!.GetConfigurationAsync(cancellation);
        form["client_id"] = options.ClientId!;
        form["client_secret"] = options.ClientSecret!;
        return await options.Backchannel.PostAsync(endpoint(endpoints) ?? throw new NotSupportedException("The identity host doesn't name this endpoint."),
            new FormUrlEncodedContent(form), cancellation);
    }
}
