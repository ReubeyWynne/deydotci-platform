using System.Net.Http.Headers;
using Microsoft.AspNetCore.Authentication;

namespace Deydotci.Web.Client;

/// <summary>Sends the access token of the person's session with each request to the API. The browser never receives it in a readable form.</summary>
public sealed class AccessTokens(IHttpContextAccessor accessor) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        var browser = accessor.HttpContext ?? throw new InvalidOperationException("A page can call the API only during a request.");
        if (await browser.GetTokenAsync("access_token") is { } token) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await base.SendAsync(request, cancellation);
    }
}
