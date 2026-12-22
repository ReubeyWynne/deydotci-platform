using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Deydotci.Web.SignIn;

/// <summary>Sends requests from this host itself to the identity host, with this host's own secret.</summary>
internal sealed class IdentityClient(IOptionsMonitor<OpenIdConnectOptions> settings)
{
    /// <summary>An access token for this host itself. It opens only the API's stream of change signals.</summary>
    public async Task<string> SignalsTokenAsync(CancellationToken cancellation)
    {
        using var answer = await PostAsync(endpoints => endpoints.TokenEndpoint, new() { ["grant_type"] = "client_credentials", ["scope"] = "signals" }, cancellation);
        answer.EnsureSuccessStatusCode();
        using var token = await JsonDocument.ParseAsync(await answer.Content.ReadAsStreamAsync(cancellation), cancellationToken: cancellation);
        return token.RootElement.GetProperty("access_token").GetString()!;
    }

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
