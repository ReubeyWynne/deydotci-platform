using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Deydotci.Platform.Api;

/// <summary>The session of the pages: its tokens, their renewal, and how it ends.</summary>
[Verifies(typeof(ApiSetup), nameof(ApiSetup.AddApi)), Verifies(typeof(ApiSetup), nameof(ApiSetup.MapApi))]
public class SessionTests(PlatformFixture app) : IClassFixture<PlatformFixture>
{
    private const string Cookie = "deydotci";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private ISecureDataFormat<AuthenticationTicket> Format => app.Web.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
        .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat;

    private string? Token(Browser browser, string name) => Format.Unprotect(browser.Cookie(Cookie))!.Properties.GetTokenValue(name);

    /// <summary>Makes the access token in the cookie look as if it expires now, so the next request renews it.</summary>
    private void Expire(Browser browser)
    {
        var ticket = Format.Unprotect(browser.Cookie(Cookie))!;
        ticket.Properties.UpdateTokenValue("expires_at", DateTimeOffset.UtcNow.ToString("o", CultureInfo.InvariantCulture));
        browser.SetCookie(Cookie, Format.Protect(ticket));
    }

    private static async Task<bool> SignedIn(Browser browser) => (await browser.Page("/")).QuerySelector(".dc-account-name") is not null;

    private async Task<HttpStatusCode> Ask(Action<HttpRequestMessage> prepare)
    {
        using var client = app.CreateDefaultClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(PlatformHost.ApiAddress, "/api/provisioning")) { Content = new StringContent("{}", MediaTypeHeaderValue.Parse("application/json")) };
        prepare(request);
        using var answer = await client.SendAsync(request, Cancel);
        return answer.StatusCode;
    }

    [Fact]
    public async Task AnExpiringTokenIsRenewedAlsoByRequestsThatArriveTogether()
    {
        using var ada = app.NewBrowser();
        await ada.SignUp("Renewing Ada");
        var first = Token(ada, "access_token");
        Assert.True(await SignedIn(ada));
        Assert.Equal(first, Token(ada, "access_token"));

        for (var round = 0; round < 5; round++)
        {
            Expire(ada);
            Assert.All(await Task.WhenAll(SignedIn(ada), SignedIn(ada), SignedIn(ada)), Assert.True);
        }
        var second = Token(ada, "access_token");
        Assert.NotEqual(first, second);
        Assert.True(await SignedIn(ada));
        Assert.Equal(second, Token(ada, "access_token"));
    }

    [Fact]
    public async Task WhileTheIdentityHostIsDownAnOpenSessionKeepsWorking()
    {
        using var ada = app.NewBrowser();
        await ada.SignUp("Patient Ada");
        Expire(ada);
        app.IdentityAnswers = false;
        try
        {
            Assert.True(await SignedIn(ada));
            // Signing out still ends the session in this browser.
            using var left = await ada.Post("/sign-out", new Dictionary<string, string>());
            Assert.Equal((HttpStatusCode.Found, "/"), (left.StatusCode, left.Headers.Location?.OriginalString));
            Assert.False(await SignedIn(ada));
        }
        finally { app.IdentityAnswers = true; }
    }

    [Fact]
    public async Task SigningOutEndsBothSessionsAndACopiedCookieCannotRenewItself()
    {
        using var ada = app.NewBrowser();
        await ada.SignUp("Leaving Ada");
        var copied = ada.Cookie(Cookie);
        using (var left = await ada.Arrive(await ada.Post("/sign-out", new Dictionary<string, string>())))
            Assert.Equal((HttpStatusCode.Found, "/"), (left.StatusCode, left.Headers.Location?.OriginalString));
        Assert.Equal(("", ""), (ada.Cookie(Cookie), ada.Cookie("deydotci.identity", PlatformHost.IdentityAddress)));
        Assert.False(await SignedIn(ada));

        using var thief = app.NewBrowser();
        thief.SetCookie(Cookie, copied);
        Expire(thief);
        Assert.False(await SignedIn(thief));
        Assert.Equal("", thief.Cookie(Cookie));
    }

    [Fact]
    public async Task AnotherSiteCannotUseTheSessionAtEitherHost()
    {
        using var ada = app.NewBrowser();
        await ada.SignUp("Targeted Ada");
        foreach (var address in new[] { "/sign-out", "/provisioning", new Uri(PlatformHost.IdentityAddress, "/development/sign-in").ToString() })
            using (var refused = await ada.Post(address, new Dictionary<string, string> { ["name"] = "Mallory" }, "https://evil.example"))
                Assert.Equal((address, HttpStatusCode.Forbidden), (address, refused.StatusCode));
        Assert.Equal("Targeted Ada", (await ada.Page("/")).QuerySelector(".dc-account-name")?.TextContent);
    }

    [Fact]
    public async Task OnlyAnAccessTokenOpensTheApi()
    {
        using var ada = app.NewBrowser();
        await ada.SignUp("Token Ada");
        var (access, identity) = (Token(ada, "access_token")!, Token(ada, "id_token")!);
        HttpStatusCode Bearer(string token) => Ask(request => request.Headers.Authorization = new("Bearer", token)).GetAwaiter().GetResult();

        // The empty body is refused, so the token itself was accepted.
        Assert.Equal(HttpStatusCode.BadRequest, Bearer(access));
        Assert.Equal(HttpStatusCode.Unauthorized, await Ask(_ => { }));
        Assert.Equal(HttpStatusCode.Unauthorized, await Ask(request => request.Headers.Add("Cookie", $"{Cookie}={ada.Cookie(Cookie)}")));
        Assert.Equal(HttpStatusCode.Unauthorized, Bearer(identity));
        Assert.Equal(HttpStatusCode.Unauthorized, Bearer(Token(ada, "refresh_token")!));
        var parts = access.Split('.');
        Assert.Equal(HttpStatusCode.Unauthorized, Bearer($"{parts[0]}.{parts[1]}.{identity.Split('.')[2]}"));
    }

    [Fact]
    public async Task TheIdentityHostTakesOnlyCompleteRequestsFromItsOwnClient()
    {
        using var client = new HttpClient(app.HandlerFor(PlatformHost.IdentityAddress)) { BaseAddress = PlatformHost.IdentityAddress };
        async Task<HttpStatusCode> Push(Action<Dictionary<string, string>> change)
        {
            var form = new Dictionary<string, string>
            {
                ["client_id"] = "deydotci-web", ["client_secret"] = "deydotci-local-web-secret", ["response_type"] = "code", ["scope"] = "openid platform",
                ["redirect_uri"] = new Uri(PlatformHost.WebAddress, "/signed-in").ToString(), ["code_challenge_method"] = "S256",
                ["code_challenge"] = "E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM",
            };
            change(form);
            using var answer = await client.PostAsync("/connect/request", new FormUrlEncodedContent(form), Cancel);
            return answer.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Created, await Push(_ => { }));
        Assert.Equal(HttpStatusCode.Unauthorized, await Push(form => form["client_secret"] = "guess"));
        Assert.Equal(HttpStatusCode.BadRequest, await Push(form => form["redirect_uri"] = "https://evil.example/signed-in"));
        Assert.Equal(HttpStatusCode.BadRequest, await Push(form => form.Remove("code_challenge")));
        // A browser can't make a request of its own.
        using var direct = await client.GetAsync($"/connect/authorize?client_id=deydotci-web&response_type=code&scope=openid&redirect_uri={PlatformHost.WebAddress}signed-in", Cancel);
        Assert.Equal(HttpStatusCode.BadRequest, direct.StatusCode);
        // Without the ID token, a link from another site can't sign anybody out.
        using var ada = app.NewBrowser();
        await ada.SignUp("Staying Ada");
        using (await ada.Get(new Uri(PlatformHost.IdentityAddress, "/connect/end-session").ToString())) { }
        Assert.NotEqual("", ada.Cookie("deydotci.identity", PlatformHost.IdentityAddress));
        // Another container reads the metadata through an address of its own, and must find endpoints that it can reach.
        using var request = new HttpRequestMessage(HttpMethod.Get, "/.well-known/openid-configuration") { Headers = { Host = "identity:8080" } };
        using var metadata = await client.SendAsync(request, Cancel);
        var endpoints = await metadata.Content.ReadFromJsonAsync<JsonElement>(Cancel);
        Assert.Equal((PlatformHost.IdentityAddress.ToString(), "http://identity:8080/connect/token"),
            (endpoints.GetProperty("issuer").GetString(), endpoints.GetProperty("token_endpoint").GetString()));
    }
}
