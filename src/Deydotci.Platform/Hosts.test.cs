using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Npgsql;
using Wolverine;
using Xunit;

namespace Deydotci.Platform;

internal static class TestHostSettings
{
    /// <summary>
    /// Wolverine gives a running step 30 seconds to finish when a host stops. Some tests hold a step open that never
    /// finishes, so their hosts wait one second.
    /// </summary>
    public static IServiceCollection StopWithoutWaiting(this IServiceCollection services) =>
        services.ConfigureWolverine(options => options.Durability.DrainTimeout = TimeSpan.FromSeconds(1));
}

/// <summary>
/// The platform in memory, with the identity host and the pages in front of it. The three hosts reach each other by
/// address, as they do in production, but no request leaves the process. The two front hosts start with the first browser.
/// </summary>
public abstract class PlatformHost : WebApplicationFactory<Program>
{
    // The providers of the tests return people to this address.
    public static readonly Uri IdentityAddress = new("http://localhost"), WebAddress = new("http://web.test"), ApiAddress = new("http://platform.test");

    private readonly Lazy<WebApplicationFactory<Deydotci.Identity.Accounts.AccountStore>> identity;
    private readonly Lazy<WebApplicationFactory<Deydotci.Web.Client.AccessTokens>> web;

    protected PlatformHost()
    {
        identity = new(() => new FrontHost<Deydotci.Identity.Accounts.AccountStore>(builder =>
        {
            ConfigureEveryHost(builder);
            ConfigureIdentity(builder.UseSetting("Issuer", IdentityAddress.ToString()).UseSetting("Web:Address", WebAddress.ToString())
                .UseSetting("Auth:DevelopmentSignIn", "true")
                .UseSetting("ConnectionStrings:Identity", new NpgsqlConnectionStringBuilder(Connection) { Database = "identity" }.ConnectionString));
        }));
        // The pages connect to the two other hosts as soon as they start, so those start first.
        web = new(() =>
        {
            _ = (Server, identity.Value.Server);
            return NewPages(ApiAddress);
        });
    }

    /// <summary>A copy of the pages that sends its requests to the API at this address.</summary>
    protected WebApplicationFactory<Deydotci.Web.Client.AccessTokens> NewPages(Uri api) => new FrontHost<Deydotci.Web.Client.AccessTokens>(builder =>
    {
        ConfigureEveryHost(builder);
        builder.UseSetting("Api:Address", api.ToString()).UseSetting("Identity:Issuer", IdentityAddress.ToString())
            .ConfigureTestServices(services => services.Configure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme,
                options => options.BackchannelHttpHandler = new TestNetwork(this)));
    });

    protected abstract string Connection { get; }

    public IServiceProvider Identity => identity.Value.Services;

    public IServiceProvider Web => web.Value.Services;

    /// <summary>While this is false, no request reaches the identity host.</summary>
    public bool IdentityAnswers { get; set; } = true;

    protected virtual void ConfigureIdentity(IWebHostBuilder builder) { }

    /// <summary>Settings for all three hosts.</summary>
    protected virtual void ConfigureEveryHost(IWebHostBuilder builder) =>
        builder.UseEnvironment("Development").UseSetting("Logging:LogLevel:Default", "Critical")
            // Each HTTP client keeps its own handlers. Only the last step, the network, is the tests' own.
            .ConfigureTestServices(services => services.AddSingleton<IHttpMessageHandlerBuilderFilter>(new LastStep(this)));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        ConfigureEveryHost(builder);
        builder.UseSetting("ConnectionStrings:Platform", Connection).UseSetting("Identity:Issuer", IdentityAddress.ToString())
            .ConfigureTestServices(services => services.StopWithoutWaiting());
    }

    public virtual HttpMessageHandler HandlerFor(Uri address) =>
        address.Host == WebAddress.Host ? web.Value.Server.CreateHandler()
        : address.Host == ApiAddress.Host ? Server.CreateHandler()
        : address.IsDefaultPort && address.Host == IdentityAddress.Host ? IdentityAnswers ? identity.Value.Server.CreateHandler() : throw new HttpRequestException("The identity host is down.")
        : throw new InvalidOperationException($"No host answers at {address}.");

    /// <summary>Approves the dedicated database of a request as staff, given the address of its progress page.</summary>
    public async Task Approve(string progress)
    {
        await using var scope = Services.CreateAsyncScope();
        var decided = await scope.ServiceProvider.GetRequiredService<Onboarding.ProvisioningRequests>().DecideAsync(
            Guid.ParseExact(progress["/provisioning/".Length..], "N"), true, "Stef", TestContext.Current.CancellationToken);
        Assert.True(decided?.Decision?.Approved);
    }

    public Browser NewBrowser() => new(this);

    public override async ValueTask DisposeAsync()
    {
        if (web.IsValueCreated) await web.Value.DisposeAsync();
        if (identity.IsValueCreated) await identity.Value.DisposeAsync();
        await base.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private sealed class FrontHost<T>(Action<IWebHostBuilder> configure) : WebApplicationFactory<T> where T : class
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => configure(builder);
    }

    /// <summary>Adds the tests' network to every client, after the client's own handlers.</summary>
    private sealed class LastStep(PlatformHost hosts) : IHttpMessageHandlerBuilderFilter
    {
        public Action<HttpMessageHandlerBuilder> Configure(Action<HttpMessageHandlerBuilder> next) => builder =>
        {
            next(builder);
            builder.AdditionalHandlers.Add(new TestNetwork(hosts));
        };
    }

    /// <summary>Hands each request to the host at its address.</summary>
    internal sealed class TestNetwork(PlatformHost hosts) : DelegatingHandler
    {
        /// <summary>The copy of the pages that answers, when a test chooses one.</summary>
        public Func<HttpMessageHandler>? Pages { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation) =>
            await new HttpMessageInvoker(Pages is { } chosen && request.RequestUri!.Host == WebAddress.Host ? chosen() : hosts.HandlerFor(request.RequestUri!)).SendAsync(request, cancellation);
    }
}

/// <summary>
/// A browser with its own cookies. An address without a host belongs to the pages. It doesn't follow redirects, except in
/// <see cref="Arrive"/>.
/// </summary>
public sealed class Browser(PlatformHost hosts) : IDisposable
{
    private readonly CookieContainer cookies = new();
    private readonly PlatformHost.TestNetwork network = new(hosts);
    private HttpClient? client;

    public HttpClient Client => client ??= new(new CookieJarHandler(cookies) { InnerHandler = network }) { BaseAddress = PlatformHost.WebAddress };

    /// <summary>
    /// Stores all cookies of one answer together, as a real browser does. CookieContainerHandler stores them one by one,
    /// so the numbered parts of a long cookie could come from two answers that arrive at the same time.
    /// </summary>
    private sealed class CookieJarHandler(CookieContainer cookies) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var site = request.RequestUri!;
            string sent;
            lock (cookies) sent = cookies.GetCookieHeader(site);
            if (sent.Length > 0) request.Headers.Add("Cookie", sent);
            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var received))
                lock (cookies) foreach (var cookie in received) cookies.SetCookies(site, cookie);
            return response;
        }
    }

    /// <summary>Chooses the copy of the pages that answers this browser from now on.</summary>
    public void Use(Func<HttpMessageHandler> pages) => network.Pages = pages;

    /// <summary>Another tab of the same browser, with the same cookies and perhaps another copy of the pages.</summary>
    public HttpClient NewTab(Func<HttpMessageHandler> pages) =>
        new(new CookieJarHandler(cookies) { InnerHandler = new PlatformHost.TestNetwork(hosts) { Pages = pages } }) { BaseAddress = PlatformHost.WebAddress };

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>A cookie's value. ASP.NET Core splits a long one into numbered parts.</summary>
    public string Cookie(string name, Uri? site = null)
    {
        var sent = cookies.GetCookies(site ?? PlatformHost.WebAddress);
        var value = sent[name]?.Value ?? "";
        return !value.StartsWith("chunks-", StringComparison.Ordinal) ? value
            : string.Concat(Enumerable.Range(1, int.Parse(value["chunks-".Length..], CultureInfo.InvariantCulture)).Select(part => sent[$"{name}C{part}"]!.Value));
    }

    /// <summary>Sets a cookie, in the same parts as ASP.NET Core.</summary>
    public void SetCookie(string name, string value, Uri? site = null)
    {
        const int longest = 4000;
        void Set(string part, string text) => cookies.SetCookies(site ?? PlatformHost.WebAddress, $"{part}={text}; path=/");
        if (value.Length <= longest) Set(name, value);
        else
        {
            var parts = value.Chunk(longest).ToArray();
            Set(name, $"chunks-{parts.Length}");
            for (var i = 0; i < parts.Length; i++) Set($"{name}C{i + 1}", new string(parts[i]));
        }
    }

    public async Task<IHtmlDocument> Page(string path)
    {
        using var response = await Get(path);
        var page = await Read(response);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {path} answered {(int)response.StatusCode}: {page.Body!.TextContent}");
        return page;
    }

    public static async Task<IHtmlDocument> Read(HttpResponseMessage response) =>
        new HtmlParser().ParseDocument(await response.Content.ReadAsStringAsync(Cancel));

    public async Task<HttpResponseMessage> Get(string address) => await Client.GetAsync(address, Cancel);

    /// <summary>
    /// Presses a button of a member in the list, as Datastar does, and returns the confirmation that it opens.
    /// <paramref name="role"/> chooses between the member's grants.
    /// </summary>
    public async Task<IHtmlDocument> Confirm(IHtmlDocument members, string member, string button, string role = "")
    {
        var entry = members.QuerySelectorAll(".member").Single(entry => entry.QuerySelector(".member-name")!.TextContent.Trim() == member);
        var pressed = entry.QuerySelectorAll("button").Single(candidate => candidate.TextContent.Trim() == button && candidate.ParentElement!.TextContent.Contains(role));
        var address = Regex.Unescape(Regex.Match(pressed.GetAttribute("data-on:click")!, "@get\\(\"([^\"]+)\"").Groups[1].Value);
        using var answer = await GetPatch(address);
        var patch = await answer.Content.ReadAsStringAsync(Cancel);
        Assert.Contains("showModal", patch);
        return new HtmlParser().ParseDocument(string.Join('\n', patch.Split('\n').Where(line => line.StartsWith("data: elements ")).Select(line => line["data: elements ".Length..])));
    }

    /// <summary>A request that Datastar makes, which an endpoint answers with patches.</summary>
    public async Task<HttpResponseMessage> GetPatch(string address)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(PlatformHost.WebAddress, address));
        request.Headers.Add("Datastar-Request", "true");
        return await Client.SendAsync(request, Cancel);
    }

    /// <summary>Posts a form from a page of the same site, or of the given one.</summary>
    public async Task<HttpResponseMessage> Post(string address, IDictionary<string, string> fields, string? origin = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(PlatformHost.WebAddress, address)) { Content = new FormUrlEncodedContent(fields) };
        request.Headers.Add("Origin", origin ?? request.RequestUri!.GetLeftPart(UriPartial.Authority));
        return await Client.SendAsync(request, Cancel);
    }

    /// <summary>Submits a rendered form, with the given values in place of the rendered ones.</summary>
    public async Task<HttpResponseMessage> Submit(IHtmlDocument page, string label, IDictionary<string, string>? values = null, Uri? at = null)
    {
        var form = page.QuerySelectorAll("form").Single(f => f.GetAttribute("aria-label") == label);
        var fields = form.QuerySelectorAll("input[name], select[name]").ToDictionary(
            field => field.GetAttribute("name")!,
            field => field is IHtmlSelectElement select ? select.Options.FirstOrDefault()?.Value ?? "" : field.GetAttribute("value") ?? "");
        foreach (var (name, value) in values ?? new Dictionary<string, string>()) fields[name] = value;
        return await Post(new Uri(at ?? PlatformHost.WebAddress, form.GetAttribute("action")!).ToString(), fields);
    }

    /// <summary>
    /// Follows a sign-in between the hosts, and returns the first answer that isn't part of it: a page, or the redirect of
    /// the pages to the address where the person wanted to be. <paramref name="provider"/> visits every other site.
    /// </summary>
    public async Task<HttpResponseMessage> Arrive(HttpResponseMessage answer, Func<Uri, Task<Uri>>? provider = null)
    {
        for (var step = 0; answer.StatusCode == HttpStatusCode.Found; step++)
        {
            var next = answer.Headers.Location!;
            var from = answer.RequestMessage!.RequestUri!;
            if (!next.IsAbsoluteUri && from.Host == PlatformHost.WebAddress.Host) break;
            Assert.True(step < 20, $"The sign-in never ended. The last redirect was from {from} to {next}.");
            answer.Dispose();
            next = new Uri(from, next);
            if (!next.IsDefaultPort) next = await (provider ?? throw new InvalidOperationException($"This browser can't visit {next}."))(next);
            answer = await Get(next.ToString());
        }
        return answer;
    }

    /// <summary>Creates an account with the development sign-in, and signs in as it.</summary>
    public Task SignUp(string name) => SignInForDevelopment("Sign in as a new person", new() { ["name"] = name });

    /// <summary>Signs in with the development sign-in as somebody who has an account.</summary>
    public Task SignInAs(string name) => SignInForDevelopment($"Sign in as {name}", []);

    private async Task SignInForDevelopment(string form, Dictionary<string, string> values)
    {
        using var chooser = await Arrive(await Get("/sign-in"));
        Assert.Equal((HttpStatusCode.OK, PlatformHost.IdentityAddress.Host), (chooser.StatusCode, chooser.RequestMessage!.RequestUri!.Host));
        using var back = await Arrive(await Submit(await Read(chooser), form, values, chooser.RequestMessage.RequestUri));
        Assert.Equal((HttpStatusCode.Found, "/"), (back.StatusCode, back.Headers.Location?.OriginalString));
    }

    /// <summary>Submits the provisioning form and follows the progress page until the root opens. Staff approve a
    /// dedicated root at once. Returns the root's path.</summary>
    public async Task<string> Provision(IDictionary<string, string> values)
    {
        using var accepted = await Submit(await Page("/"), "Provision a root organisation", values);
        var progress = accepted.Headers.Location?.OriginalString ?? "";
        Assert.True(accepted.StatusCode == HttpStatusCode.Found && progress.StartsWith("/provisioning/"),
            $"Expected the progress page but got {(int)accepted.StatusCode}: {await accepted.Content.ReadAsStringAsync(Cancel)}");
        if (values.TryGetValue("storage", out var storage) && storage == "dedicated") await hosts.Approve(progress);
        return await Opened(progress);
    }

    public Task<string> Provision(string name, string storage = "shared") => Provision(new Dictionary<string, string> { ["name"] = name, ["storage"] = storage });

    /// <summary>Polls a progress page until it redirects to the root.</summary>
    public async Task<string> Opened(string progress)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            using var response = await Get(progress);
            if (response.StatusCode == HttpStatusCode.Found && response.Headers.Location!.OriginalString.StartsWith("/orgs/"))
                return response.Headers.Location.OriginalString;
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{progress} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Cancel)}");
            Assert.True(DateTime.UtcNow < deadline, $"{progress} didn't open within 30 seconds.");
            await Task.Delay(100, Cancel);
        }
    }

    /// <summary>Creates an invitation and returns its path.</summary>
    public async Task<string> Invite(string organisation, string name)
    {
        using var response = await Submit(await Page(organisation + "/members"), "Invite a member", new Dictionary<string, string> { ["name"] = name });
        return new Uri((await Read(response)).QuerySelector(".invitation-link")!.TextContent).AbsolutePath;
    }

    /// <summary>Accepts an invitation and follows the progress page until the organisation opens. Returns its path.</summary>
    public async Task<string> Join(string invitation)
    {
        using var accepted = await Post(invitation + "/accept", new Dictionary<string, string>());
        Assert.True(accepted.StatusCode == HttpStatusCode.Found, $"The invitation answered {(int)accepted.StatusCode}.");
        return await Opened(accepted.Headers.Location!.OriginalString);
    }

    public void Dispose() => client?.Dispose();
}
