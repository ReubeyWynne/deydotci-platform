using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using Deydotci.Platform.Access;
using Deydotci.Platform.Api;
using Deydotci.Platform.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using Testcontainers.PostgreSql;
using Wolverine;
using Xunit;
using Pages = Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Deydotci.Web.Client.AccessTokens>;

namespace Deydotci.Platform.Signals;

/// <summary>
/// Two copies of the API and two of the pages over one PostgreSQL. The first copy of the pages uses the first copy of the
/// API and the second uses the second, so a change crosses between them only through PostgreSQL. When a copy of the API
/// stops, its requests go to the other one, as a load balancer sends them.
/// </summary>
public sealed class TwoOfEachHost : PlatformHost, IAsyncLifetime
{
    private static readonly Uri SecondApi = new("http://platform-2.test");

    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly List<IAsyncDisposable> copies = [];
    private WebApplicationFactory<Program>?[] apis = [];
    private Pages?[] pages = [];

    protected override string Connection => postgres.GetConnectionString();

    /// <summary>While this is false, no copy of the pages can start to receive signals.</summary>
    public bool SignalsAnswer { get; set; } = true;

    public async ValueTask InitializeAsync()
    {
        await postgres.StartAsync(TestContext.Current.CancellationToken);
        // The first copy creates the databases, as the first one of a release does.
        _ = Server;
        // Both copies of the pages call the identity host at once. The test server would then start it twice, and the second start fails.
        _ = Identity;
        apis = [this, NewApi()];
        pages = [NewPages(ApiAddress), NewPages(SecondApi)];
        copies.AddRange(pages!);
        foreach (var copy in pages) _ = copy!.Server;
    }

    private WebApplicationFactory<Program> NewApi()
    {
        var api = WithWebHostBuilder(_ => { });
        _ = api.Server;
        copies.Add(api);
        return api;
    }

    /// <summary>Answers for one copy of the pages, or for the other one while that copy is stopped.</summary>
    public Func<HttpMessageHandler> PagesCopy(int index) => () => (pages[index] ?? pages[1 - index] ?? throw new HttpRequestException("No copy of the pages runs.")).Server.CreateHandler();

    public override HttpMessageHandler HandlerFor(Uri address)
    {
        if (address.Host != ApiAddress.Host && address.Host != SecondApi.Host) return address.Host == WebAddress.Host ? PagesCopy(0)() : base.HandlerFor(address);
        if (!SignalsAnswer && address.AbsolutePath == SignalEndpoints.Path) throw new HttpRequestException("The signals are down.");
        var index = address.Host == ApiAddress.Host ? 0 : 1;
        return (apis[index] ?? apis[1 - index] ?? throw new HttpRequestException("No copy of the API runs.")).Server.CreateHandler();
    }

    public IServiceProvider PagesServices(int index) => pages[index]!.Services;

    /// <summary>Stops a copy of the pages, as a release does. It returns once the host has ended.</summary>
    public async Task StopPages(int index)
    {
        var stopping = pages[index]!;
        pages[index] = null;
        await stopping.DisposeAsync();
    }

    public void StartPages(int index)
    {
        var copy = NewPages(index == 0 ? ApiAddress : SecondApi);
        copies.Add(copy);
        _ = copy.Server;
        pages[index] = copy;
    }

    /// <summary>Stops the second copy of the API. The first one belongs to the tests' own services.</summary>
    public async Task StopSecondApi()
    {
        var stopping = apis[1]!;
        apis[1] = null;
        await stopping.DisposeAsync();
    }

    public void StartSecondApi() => apis[1] = NewApi();

    public override async ValueTask DisposeAsync()
    {
        try
        {
            foreach (var copy in Enumerable.Reverse(copies)) await copy.DisposeAsync();
            await base.DisposeAsync();
        }
        finally { await postgres.DisposeAsync(); }
    }
}

/// <summary>The live members and workforce pages across copies of the hosts, when everything runs and when something stops.</summary>
[Verifies(typeof(ChangeSender)), Verifies(typeof(ChangeFeed)), Verifies(typeof(CommitListener)), Verifies(typeof(SignalEndpoints)), Verifies(typeof(SignalConnections)), Verifies(typeof(SignalsSetup))]
[Trait("Category", "slow")]
public sealed class LivePagesTests(TwoOfEachHost hosts) : IClassFixture<TwoOfEachHost>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private Browser NewBrowser(int copy = 0)
    {
        var browser = hosts.NewBrowser();
        browser.Use(hosts.PagesCopy(copy));
        return browser;
    }

    private async Task<(Browser Browser, string Organisation)> Founder(string name, string storage = "shared")
    {
        var founder = NewBrowser();
        await founder.SignUp(name);
        return (founder, await founder.Provision(name + "'s organisation", storage));
    }

    private async Task<Browser> Joined(Browser founder, string organisation, string name, int copy = 0)
    {
        var invitation = await founder.Invite(organisation, name);
        var person = NewBrowser(copy);
        await person.SignUp(name);
        Assert.Equal(organisation, await person.Join(invitation));
        return person;
    }

    private Task<LiveTab> Open(Browser browser, string organisation, int copy) => LiveTab.OpenAsync(browser, hosts.PagesCopy(copy), organisation + "/members");

    private static string Option(IHtmlDocument page, string select, string text) => page.QuerySelectorAll("form")
        .Single(form => form.GetAttribute("aria-label") == "Grant access").QuerySelectorAll($"select[name={select}] option").Single(option => option.TextContent.Trim().EndsWith(text)).GetAttribute("value")!;

    private static async Task Done(Task<HttpResponseMessage> request)
    {
        using var answer = await request;
        Assert.True(answer.StatusCode is HttpStatusCode.Found or HttpStatusCode.SeeOther, $"Expected a redirect but got {(int)answer.StatusCode}.");
    }

    private static async Task Grant(Browser from, string organisation, string member, string role, string unit)
    {
        var page = await from.Page(organisation + "/members");
        await Done(from.Submit(page, "Grant access", new Dictionary<string, string> { ["member"] = Option(page, "member", member), ["role"] = role, ["unit"] = Option(page, "unit", unit) }));
    }

    private static async Task AddUnit(Browser founder, string organisation, string name) =>
        await Done(founder.Submit(await founder.Page(organisation), "Add a unit", new Dictionary<string, string> { ["name"] = name }));

    [Theory, InlineData("shared"), InlineData("dedicated")]
    public async Task AChangeReachesTheViewersOfEveryCopyAndNoOtherOrganisation(string storage)
    {
        var (ada, organisation) = await Founder($"Live Ada {storage}", storage);
        var (eve, other) = await Founder($"Other Eve {storage}");
        await using var first = await Open(ada, organisation, 0);
        await using var second = await Open(ada, organisation, 1);
        await using var elsewhere = await Open(eve, other, 1);

        using (await Joined(ada, organisation, "Ben", copy: 1)) { }
        await first.Shows("Ben");
        await second.Shows("Ben");
        // The form still offers the members from before, and the page says so.
        await second.Until(() => second.FormIsOutdated, "the page said that its form is out of date");
        await Grant(ada, organisation, "Ben", "workforce-reader", $"Live Ada {storage}'s organisation");
        await first.Shows("Workforce reader on");
        await second.Shows("Workforce reader on");

        Assert.Equal((0, 1), (elsewhere.Patches, elsewhere.Connections));
        ada.Dispose();
        eve.Dispose();
    }

    [Fact]
    public async Task EachViewerGetsOnlyWhatTheirOwnScopeCovers()
    {
        var (ada, organisation) = await Founder("Scoped Ada");
        await AddUnit(ada, organisation, "North");
        await AddUnit(ada, organisation, "South");
        using var nadia = await Joined(ada, organisation, "Nadia");
        using var sam = await Joined(ada, organisation, "Sam");
        await Grant(ada, organisation, "Nadia", "administrator", "North");
        await Grant(ada, organisation, "Sam", "workforce-reader", "South");
        await using var all = await Open(ada, organisation, 0);
        await using var north = await Open(nadia, organisation, 1);
        Assert.DoesNotContain("Sam", north.Text);

        await Grant(ada, organisation, "Sam", "workforce-editor", "South");
        await all.Shows("Workforce editor on");
        // Nadia's stream read again and found nothing new, so nothing says that something happened in South.
        await Task.Delay(1500, Cancel);
        Assert.Equal(0, north.Patches);

        await Grant(ada, organisation, "Sam", "workforce-reader", "North");
        await north.Shows("Sam");
        Assert.DoesNotContain("South", north.Text);
        ada.Dispose();
    }

    [Fact]
    public async Task TheWorkersListFollowsEachViewersScope()
    {
        var (ada, organisation) = await Founder("Hiring Ada");
        var workers = organisation + "/workers";
        await AddUnit(ada, organisation, "North");
        await AddUnit(ada, organisation, "South");
        await Done(ada.Submit(await ada.Page(organisation), "Add an employer", new Dictionary<string, string> { ["name"] = "Acme" }));
        using var nadia = await Joined(ada, organisation, "Nadia");
        await Grant(ada, organisation, "Nadia", "workforce-reader", "North");
        await using var all = await LiveTab.OpenAsync(ada, hosts.PagesCopy(0), workers);
        await using var north = await LiveTab.OpenAsync(nadia, hosts.PagesCopy(1), workers);

        var form = await ada.Page(workers);
        string Unit(string name) => form.QuerySelectorAll("select[name=unit] option").Single(option => option.TextContent.Trim().EndsWith(name)).GetAttribute("value")!;
        Task Register(string name, string unit) => Done(ada.Post(workers, new Dictionary<string, string>
        {
            ["worker"] = Guid.CreateVersion7().ToString("N"), ["name"] = name, ["unit"] = Unit(unit), ["first-day"] = "2026-01-05",
            ["employer"] = form.QuerySelector("[name=employer]") is IHtmlSelectElement choice ? choice.Options[0].Value : form.QuerySelector("[name=employer]")!.GetAttribute("value")!,
        }));
        await Register("Sol", "South");
        await all.Shows("Sol");
        // Nadia's stream read again and found nothing new, so nothing says that somebody started in South.
        await Task.Delay(1500, Cancel);
        Assert.Equal(0, north.Patches);
        await Register("Nell", "North");
        await north.Shows("Nell");
        await all.Shows("Records you can read: 2");
        Assert.DoesNotContain("Sol", north.Text);

        // The form still offers the units from before, and the page says so.
        Assert.False(all.FormIsOutdated);
        await AddUnit(ada, organisation, "West");
        await all.Until(() => all.FormIsOutdated, "the page said that its form is out of date");

        await Done(ada.Submit(await ada.Confirm(await ada.Page(organisation + "/members"), "Nadia", "Revoke", "Workforce reader"), "Revoke Workforce reader from Nadia"));
        await north.Hides("Nell");
        ada.Dispose();
    }

    [Fact]
    public async Task AMemberWhoLosesAccessLosesTheDataAndTheStream()
    {
        var (ada, organisation) = await Founder("Revoking Ada");
        using var nadia = await Joined(ada, organisation, "Nadia");
        using var ben = await Joined(ada, organisation, "Ben");
        await Grant(ada, organisation, "Nadia", "administrator", "Revoking Ada's organisation");
        await using var tab = await Open(nadia, organisation, 1);
        Assert.Contains("Ben", tab.Text);

        await Done(ada.Submit(await ada.Confirm(await ada.Page(organisation + "/members"), "Nadia", "End membership"), "End the membership of Nadia"));
        await tab.Shows("you don't have access to it");
        Assert.DoesNotContain("Ben", tab.Text);
        await tab.Until(() => tab.Ended, "the page stopped asking");
        ada.Dispose();
    }

    [Fact]
    public async Task AReconnectShowsWhatNoSignalAnnounced()
    {
        var (ada, organisation) = await Founder("Quiet Ada");
        using var ben = await Joined(ada, organisation, "Ben");
        hosts.SignalsAnswer = false;
        try
        {
            await hosts.StopPages(1);
            hosts.StartPages(1);
            await using var tab = await Open(ada, organisation, 1);
            await GrantUntil(organisation, "Ben", DateTimeOffset.UtcNow.AddSeconds(4));
            await Task.Delay(1500, Cancel);
            Assert.DoesNotContain("Workforce reader on", tab.Text);

            // The signal is lost for good, and the next connection reads all the same.
            tab.Drop();
            await tab.Shows("Workforce reader on");
            Assert.Contains("active", tab.Text);
            // No event marks the moment at which a grant runs out.
            await Task.Delay(3500, Cancel);
            tab.Drop();
            await tab.Shows("expired");
        }
        finally { hosts.SignalsAnswer = true; }
        ada.Dispose();
    }

    /// <summary>Grants until a moment. The form takes only whole days.</summary>
    private async Task GrantUntil(string organisation, string member, DateTimeOffset until)
    {
        var root = new RootOrganisationId(Guid.ParseExact(organisation["/orgs/".Length..], "N"));
        await using var scope = hosts.Services.CreateAsyncScope();
        await using var session = scope.ServiceProvider.GetRequiredService<Marten.IDocumentStore>().LightweightSession(root.ToTenantId());
        var members = await Marten.QueryableExtensions.ToListAsync(session.Query<MemberAccess>(), Cancel);
        var founder = members.Single(m => m.DisplayName != member);
        var chart = (await session.Events.FetchLatest<Organisations.OrganisationChart>(root.Value, Cancel))!;
        await scope.ServiceProvider.GetRequiredService<IMessageBus>().InvokeForTenantAsync(root.ToTenantId(), new GrantAccess(root, founder.Membership,
            members.Single(m => m.DisplayName == member).Membership, GrantId.New(), RoleCatalogue.WorkforceReader.Id, AccessScope.Subtree(chart.Units[0].Id), null, until), Cancel);
    }

    [Fact]
    public async Task PagesStayCurrentWhenACopyOfEitherHostStops()
    {
        var (ada, organisation) = await Founder("Steady Ada");
        await using var first = await Open(ada, organisation, 0);
        await using var second = await Open(ada, organisation, 1);

        var started = DateTime.UtcNow;
        await hosts.StopSecondApi();
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10), "The open signal stream delayed the end of the API.");
        using (await Joined(ada, organisation, "Ben")) { }
        await first.Shows("Ben");
        await second.Shows("Ben");
        hosts.StartSecondApi();

        started = DateTime.UtcNow;
        await hosts.StopPages(1);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(10), "The live streams delayed the end of the pages.");
        using (await Joined(ada, organisation, "Cleo")) { }
        await first.Shows("Cleo");
        await second.Shows("Cleo");
        Assert.True(second.Connections > 1);
        hosts.StartPages(1);
        ada.Dispose();
    }

    [Fact]
    public async Task ABrokenListenerConnectsAgainAndEveryPageReadsAgain()
    {
        var (ada, organisation) = await Founder("Broken Ada");
        await using var tab = await Open(ada, organisation, 1);
        await using (var server = NpgsqlDataSource.Create(hosts.Services.GetRequiredService<Tenancy.TenantDatabaseOptions>().ServerConnectionString))
        await using (var end = server.CreateCommand($"select count(pg_terminate_backend(pid)) from pg_stat_activity where application_name = '{SignalConnections.ApplicationName}'"))
            Assert.True((long)(await end.ExecuteScalarAsync(Cancel))! >= 2);
        using (await Joined(ada, organisation, "Ben")) { }
        await tab.Shows("Ben");
        Assert.Equal(1, tab.Connections);
        ada.Dispose();
    }

    private ISecureDataFormat<AuthenticationTicket> Format => hosts.PagesServices(0).GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>()
        .Get(CookieAuthenticationDefaults.AuthenticationScheme).TicketDataFormat;

    private void Change(Browser browser, Action<AuthenticationProperties> change)
    {
        var ticket = Format.Unprotect(browser.Cookie("deydotci"))!;
        change(ticket.Properties);
        browser.SetCookie("deydotci", Format.Protect(ticket));
    }

    private static string Text(DateTimeOffset time) => time.ToString("o", CultureInfo.InvariantCulture);

    [Fact]
    public async Task SeveralTabsRenewOneSessionThroughBothCopies()
    {
        var (ada, organisation) = await Founder("Tabbed Ada");
        var tabs = new List<LiveTab>();
        for (var i = 0; i < 6; i++) tabs.Add(await Open(ada, organisation, i % 2));
        for (var round = 0; round < 3; round++)
        {
            var token = Format.Unprotect(ada.Cookie("deydotci"))!.Properties.GetTokenValue("access_token");
            Change(ada, properties => properties.UpdateTokenValue("expires_at", Text(DateTimeOffset.UtcNow)));
            var before = tabs.Select(tab => tab.Connections).ToArray();
            foreach (var tab in tabs) tab.Drop();
            foreach (var (tab, count) in tabs.Zip(before)) await tab.Until(() => tab.Connections > count, "the stream opened again");
            Assert.NotEqual(token, Format.Unprotect(ada.Cookie("deydotci"))!.Properties.GetTokenValue("access_token"));
        }
        using (await Joined(ada, organisation, "Ben")) { }
        foreach (var tab in tabs)
        {
            await tab.Shows("Ben");
            Assert.False(tab.Ended);
            await tab.DisposeAsync();
        }
        ada.Dispose();
    }

    [Fact]
    public async Task AnEndedSessionLeavesALinkAndNoMoreRequests()
    {
        var (ada, organisation) = await Founder("Leaving Ada");
        await using var tab = await Open(ada, organisation, 1);
        await Done(ada.Post("/sign-out", new Dictionary<string, string>()));
        tab.Drop();
        await tab.Shows("Your session has ended");
        await tab.Until(() => tab.Ended, "the page stopped asking");
        // What the person was typing stays, because the rest of the page does.
        Assert.Contains("Invite a member", tab.Text);
        ada.Dispose();
    }

    [Fact]
    public async Task AnOpenPageDoesNotKeepAnIdleSessionAlive()
    {
        var (ada, organisation) = await Founder("Idle Ada");
        await using var tab = await Open(ada, organisation, 1);
        void LastActive(TimeSpan ago) => Change(ada, properties => properties.SetString("last_active", Text(DateTimeOffset.UtcNow - ago)));
        string? Noted() => Format.Unprotect(ada.Cookie("deydotci"))!.Properties.GetString("last_active");

        LastActive(TimeSpan.FromHours(11));
        var noted = Noted();
        tab.Drop();
        await tab.Until(() => tab.Connections == 2, "the stream opened again");
        Assert.Equal(noted, Noted());
        await ada.Page("/");
        Assert.NotEqual(noted, Noted());

        LastActive(TimeSpan.FromHours(12));
        tab.Drop();
        await tab.Shows("Your session has ended");
        Assert.Equal("", ada.Cookie("deydotci"));
        ada.Dispose();
    }

    [Fact]
    public async Task APatchHoldsOnlyTheMemberWhoChanged()
    {
        var (ada, organisation) = await Founder("Frugal Ada");
        using var ben = await Joined(ada, organisation, "Ben");
        using var cleo = await Joined(ada, organisation, "Cleo");
        var id = Option(await ada.Page(organisation + "/members"), "member", "Ben");
        await using var tab = await Open(ada, organisation, 0);
        await Grant(ada, organisation, "Ben", "workforce-reader", "Frugal Ada's organisation");
        await tab.Shows("Workforce reader on");
        // The same copy still has the answer that the page shows.
        await tab.DropDuring(() => Grant(ada, organisation, "Ben", "workforce-editor", "Frugal Ada's organisation"));
        await tab.Shows("Workforce editor on");
        Assert.All(tab.Patched, patched => Assert.Equal("member-" + id, patched));
        ada.Dispose();
    }

    [Fact]
    public async Task APageFromAnotherReleaseAsksForAReload()
    {
        var (ada, organisation) = await Founder("Older Ada");
        using var answer = await ada.GetPatch($"{organisation}/members/live?release=older");
        var body = await answer.Content.ReadAsStringAsync(Cancel);
        Assert.Contains("This page has a new version.", body);
        Assert.DoesNotContain("member-list", body);
        ada.Dispose();
    }

    [Fact]
    public async Task OnlyTheTokenOfAHostOpensTheSignalsAndItOpensNothingElse()
    {
        var (ada, organisation) = await Founder("Curious Ada");
        using var api = hosts.CreateDefaultClient();
        async Task<HttpStatusCode> Ask(string path, string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(PlatformHost.ApiAddress, path));
            if (token is not null) request.Headers.Authorization = new("Bearer", token);
            using var answer = await api.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Cancel);
            return answer.StatusCode;
        }
        async Task<string> HostToken(string scope)
        {
            using var identity = new HttpClient(hosts.HandlerFor(PlatformHost.IdentityAddress)) { BaseAddress = PlatformHost.IdentityAddress };
            using var answer = await identity.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials", ["scope"] = scope, ["client_id"] = "deydotci-web",
                ["client_secret"] = hosts.PagesServices(0).GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["Identity:Secret"]!,
            }), Cancel);
            using var json = System.Text.Json.JsonDocument.Parse(await answer.Content.ReadAsStringAsync(Cancel));
            return json.RootElement.GetProperty("access_token").GetString()!;
        }

        var person = Format.Unprotect(ada.Cookie("deydotci"))!.Properties.GetTokenValue("access_token");
        Assert.Equal(HttpStatusCode.Unauthorized, await Ask(SignalEndpoints.Path, null));
        Assert.Equal(HttpStatusCode.NotFound, await Ask(SignalEndpoints.Path, person));
        // Even a token that the host asks for with the people's scope carries only the one for signals.
        foreach (var token in new[] { await HostToken("signals"), await HostToken("platform") })
        {
            Assert.Equal(HttpStatusCode.OK, await Ask(SignalEndpoints.Path, token));
            Assert.Equal(HttpStatusCode.NotFound, await Ask($"/api{organisation}/members", token));
            Assert.Equal(HttpStatusCode.NotFound, await Ask($"/api/provisioning/{Guid.NewGuid():N}", token));
        }
        ada.Dispose();
    }
}
