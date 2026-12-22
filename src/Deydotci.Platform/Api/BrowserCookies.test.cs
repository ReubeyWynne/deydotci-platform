using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Shared;
using Deydotci.Web.Client;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Deydotci.Platform.Api;

/// <summary>The session travels from the browser through a page to the API, and each answer travels back.</summary>
[Verifies(typeof(ApiSetup), nameof(ApiSetup.AddApi)), Verifies(typeof(ApiSetup), nameof(ApiSetup.MapApi))]
public class BrowserCookiesTests(PlatformFixture app) : IClassFixture<PlatformFixture>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Sends one request with these cookies, and returns the status and every cookie of the answer.</summary>
    private async Task<(HttpStatusCode Status, string[] Cookies)> Send(HttpMethod method, string path, string? cookie = null, string origin = "https://localhost")
    {
        using var client = app.CreateDefaultClient();
        using var request = new HttpRequestMessage(method, "https://localhost" + path);
        request.Headers.Add("Origin", origin);
        if (cookie is not null) request.Headers.Add("Cookie", cookie);
        using var response = await client.SendAsync(request, Cancel);
        return (response.StatusCode, response.Headers.TryGetValues("Set-Cookie", out var cookies) ? [.. cookies] : []);
    }

    /// <summary>A session that began at the given time, for an identity that needs no account.</summary>
    private string Session(DateTimeOffset issued)
    {
        const string scheme = CookieAuthenticationDefaults.AuthenticationScheme;
        var options = app.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme);
        var principal = SessionCookie.Principal(new(), IdentityId.New(), new(SessionAuthentication.Development, issued));
        return "deydotci=" + options.TicketDataFormat.Protect(new(principal, new() { IssuedUtc = issued, ExpiresUtc = issued + options.ExpireTimeSpan }, scheme));
    }

    [Fact]
    public async Task ACookieFromTheApiIsSecureWhenTheBrowsersConnectionIs()
    {
        var (status, cookies) = await Send(HttpMethod.Get, "/");
        Assert.Equal(HttpStatusCode.OK, status);
        var bootstrap = Assert.Single(cookies);
        Assert.StartsWith("deydotci.bootstrap=", bootstrap);
        Assert.Contains("; secure", bootstrap);
        Assert.Contains("; httponly", bootstrap);
    }

    [Fact]
    public async Task OnlyTheApiExtendsASessionSoAPageNeverBringsOneBack()
    {
        // Past half of its life, a session is extended by the next request.
        var old = Session(DateTimeOffset.UtcNow.AddHours(-7));
        Assert.StartsWith("deydotci=", Assert.Single((await Send(HttpMethod.Get, "/", old)).Cookies, cookie => cookie.StartsWith("deydotci=")));

        // Signing out answers with the deletion alone. An extension after it would undo it.
        var (status, cookies) = await Send(HttpMethod.Post, "/sign-out", old);
        Assert.Equal(HttpStatusCode.Found, status);
        Assert.StartsWith("deydotci=;", Assert.Single(cookies, cookie => cookie.StartsWith("deydotci=")));
    }

    [Fact]
    public async Task AnotherSiteCannotUseTheSessionThroughAPageOrTheApi()
    {
        var session = Session(DateTimeOffset.UtcNow);
        foreach (var (method, path) in new[] { (HttpMethod.Post, "/sign-out"), (HttpMethod.Delete, "/api/session") })
        {
            var (status, cookies) = await Send(method, path, session, "https://evil.example");
            Assert.Equal((HttpStatusCode.Forbidden, 0), (status, cookies.Length));
        }
    }
}
