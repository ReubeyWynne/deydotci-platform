using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Deydotci.Platform.Access;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Xunit;

namespace Deydotci.Platform;

public sealed class PlatformFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public async ValueTask InitializeAsync() => await postgres.StartAsync(TestContext.Current.CancellationToken);

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseEnvironment("Development")
            .UseSetting("ConnectionStrings:Platform", postgres.GetConnectionString())
            .UseSetting("Auth:DevelopmentSignIn", "true")
            .UseSetting("Logging:LogLevel:Default", "Critical");

    /// <summary>A browser-like client with its own cookies, which doesn't follow redirects.</summary>
    public Browser NewBrowser()
    {
        var client = CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        client.DefaultRequestHeaders.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        return new Browser(client);
    }

    public override async ValueTask DisposeAsync()
    {
        try { await base.DisposeAsync(); }
        finally { await postgres.DisposeAsync(); }
    }
}

public sealed class Browser(HttpClient client) : IDisposable
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async Task<IHtmlDocument> Page(string path)
    {
        using var response = await client.GetAsync(path, Cancel);
        var html = await response.Content.ReadAsStringAsync(Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"GET {path} answered {(int)response.StatusCode}: {html}");
        return new HtmlParser().ParseDocument(html);
    }

    public async Task<HttpResponseMessage> Get(string path) => await client.GetAsync(path, Cancel);

    public async Task<HttpResponseMessage> Post(string path, IDictionary<string, string> fields) =>
        await client.PostAsync(path, new FormUrlEncodedContent(fields), Cancel);

    /// <summary>Submits a rendered form, with the given values in place of the rendered ones.</summary>
    public async Task<HttpResponseMessage> Submit(IHtmlDocument page, string label, IDictionary<string, string>? values = null)
    {
        var form = page.QuerySelectorAll("form").Single(f => f.GetAttribute("aria-label") == label);
        var fields = form.QuerySelectorAll("input[name], select[name]").ToDictionary(
            field => field.GetAttribute("name")!,
            field => field is IHtmlSelectElement select ? select.Options.FirstOrDefault()?.Value ?? "" : field.GetAttribute("value") ?? "");
        foreach (var (name, value) in values ?? new Dictionary<string, string>()) fields[name] = value;
        return await Post(form.GetAttribute("action")!, fields);
    }

    public void Dispose() => client.Dispose();
}

/// <summary>The board examples for delegating access to one subtree, end to end through the pages and PostgreSQL.</summary>
public class ProgramTests(PlatformFixture app) : IClassFixture<PlatformFixture>
{
    private static string OptionValue(IHtmlDocument page, string label, string select, string text) =>
        page.QuerySelectorAll("form").Single(f => f.GetAttribute("aria-label") == label)
            .QuerySelector($"select[name='{select}']")!.QuerySelectorAll("option")
            .Single(option => option.TextContent.Trim().TrimStart('·', ' ') == text).GetAttribute("value")!;

    private static async Task Ok(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.True(response.StatusCode == HttpStatusCode.Found,
            $"Expected a redirect but got {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    private static async Task Refused(HttpStatusCode expected, Task<HttpResponseMessage> request)
    {
        using var response = await request;
        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task FoundingAdministratorDelegatesNorthAndRevokesIt()
    {
        using var founder = app.NewBrowser();

        // Provision a shared root organisation and become its founding administrator.
        var home = await founder.Page("/");
        using var provisioned = await founder.Submit(home, "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Acme", ["founder"] = "Ada" });
        Assert.Equal(HttpStatusCode.Found, provisioned.StatusCode);
        var orgPath = provisioned.Headers.Location!.OriginalString;
        Assert.StartsWith("/orgs/", orgPath);

        // Build the chart: North with North East beneath it, and South.
        var page = await founder.Page(orgPath);
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string> { ["name"] = "North" }));
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string> { ["name"] = "South" }));
        page = await founder.Page(orgPath);
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string>
        {
            ["name"] = "North East", ["parent"] = OptionValue(page, "Add a unit", "parent", "North"),
        }));

        // Register a record in each unit.
        page = await founder.Page(orgPath);
        foreach (var (name, unit) in new[] { ("Nell", "North"), ("Ned", "North East"), ("Sam", "South") })
            await Ok(founder.Submit(page, "Register a worker", new Dictionary<string, string>
            {
                ["name"] = name, ["unit"] = OptionValue(page, "Register a worker", "unit", unit),
                ["worker"] = Guid.NewGuid().ToString("N"),
            }));

        // Invite a second administrator and a reader.
        await Ok(founder.Submit(page, "Add a member", new Dictionary<string, string> { ["name"] = "Nadia" }));
        await Ok(founder.Submit(page, "Add a member", new Dictionary<string, string> { ["name"] = "Rob" }));
        page = await founder.Page(orgPath);
        var north = OptionValue(page, "Grant access", "unit", "North");
        var south = OptionValue(page, "Grant access", "unit", "South");
        var nadia = OptionValue(page, "Grant access", "member", "Nadia");
        var rob = OptionValue(page, "Grant access", "member", "Rob");
        await Ok(founder.Submit(page, "Grant access", new Dictionary<string, string>
        {
            ["member"] = nadia, ["role"] = "administrator", ["unit"] = north, ["scope"] = "subtree",
        }));

        // Example 1: an administrator within North grants workforce read access for North.
        using var delegate_ = app.NewBrowser();
        await SignInAs(delegate_, "Nadia");
        page = await delegate_.Page(orgPath);
        await Ok(delegate_.Submit(page, "Grant access", new Dictionary<string, string>
        {
            ["member"] = rob, ["role"] = "workforce-reader", ["unit"] = north, ["scope"] = "subtree",
            ["grant"] = Guid.NewGuid().ToString("N"),
        }));

        // Example 2: the same administrator can't grant access to South, and nothing is appended.
        var robEvents = await EventCount(orgPath, "Rob");
        await Refused(HttpStatusCode.Forbidden, delegate_.Submit(page, "Grant access", new Dictionary<string, string>
        {
            ["member"] = rob, ["role"] = "workforce-reader", ["unit"] = south, ["scope"] = "subtree",
            ["grant"] = Guid.NewGuid().ToString("N"),
        }));
        Assert.Equal(robEvents, await EventCount(orgPath, "Rob"));

        // Example 3: the reader sees North and North East, and nothing from South in lists, totals, exports or URLs.
        using var reader = app.NewBrowser();
        await SignInAs(reader, "Rob");
        page = await reader.Page(orgPath);
        Assert.Equal("Records you can read: 2", page.QuerySelector(".total")!.TextContent.Trim());
        var names = page.QuerySelectorAll("table tbody tr td:first-child").Select(cell => cell.TextContent.Trim()).ToArray();
        Assert.Equal(["Ned", "Nell"], names);
        using (var export = await reader.Get($"{orgPath}/workers.csv"))
        {
            var csv = await export.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
            Assert.Contains("\"Nell\"", csv);
            Assert.Contains("\"Ned\"", csv);
            Assert.DoesNotContain("Sam", csv);
        }
        var founderPage = await founder.Page(orgPath);
        var samLink = founderPage.QuerySelectorAll("table a").Single(a => a.TextContent.Trim() == "Sam").GetAttribute("href")!;
        var nellLink = founderPage.QuerySelectorAll("table a").Single(a => a.TextContent.Trim() == "Nell").GetAttribute("href")!;
        await Refused(HttpStatusCode.NotFound, reader.Get(samLink));
        using (var nell = await reader.Get(nellLink)) Assert.Equal(HttpStatusCode.OK, nell.StatusCode);
        Assert.Null(page.QuerySelectorAll("form").FirstOrDefault(f => f.GetAttribute("aria-label") == "Register a worker"));
        await Refused(HttpStatusCode.Forbidden, reader.Post($"{orgPath}/workers", new Dictionary<string, string>
        {
            ["name"] = "Mallory", ["unit"] = north, ["worker"] = Guid.NewGuid().ToString("N"),
        }));

        // Example 4: revoking the grant denies the next operation, although the reader's cookie is still valid.
        page = await delegate_.Page(orgPath);
        var revoke = page.QuerySelectorAll("form").Single(f => f.GetAttribute("aria-label") == "Revoke Workforce reader from Rob");
        await Ok(delegate_.Post(revoke.GetAttribute("action")!, revoke.QuerySelectorAll("input[name]")
            .ToDictionary(i => i.GetAttribute("name")!, i => i.GetAttribute("value")!)));
        await Refused(HttpStatusCode.Forbidden, reader.Get($"{orgPath}/workers.csv"));
        await Refused(HttpStatusCode.Forbidden, reader.Get(nellLink));
        page = await reader.Page(orgPath);
        Assert.Equal("Records you can read: 0", page.QuerySelector(".total")!.TextContent.Trim());
    }

    [Fact]
    public async Task ProvisioningRetryCreatesNothingTwice()
    {
        using var scope = app.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<Wolverine.IMessageBus>();
        var command = new Onboarding.ProvisionOrganisation(Shared.RootOrganisationId.New(), Shared.OrganisationUnitId.New(), "Retry Ltd",
            Shared.IdentityId.New(), "Ria", Shared.MembershipId.New(), Shared.GrantId.New());
        await bus.InvokeForTenantAsync(command.Organisation.ToTenantId(), command, TestContext.Current.CancellationToken);
        await bus.InvokeForTenantAsync(command.Organisation.ToTenantId(), command, TestContext.Current.CancellationToken);

        var store = app.Services.GetRequiredService<IDocumentStore>();
        await using var session = store.QuerySession(command.Organisation.ToTenantId());
        var members = await session.Query<MemberAccess>().ToListAsync(TestContext.Current.CancellationToken);
        var founder = Assert.Single(members);
        Assert.Single(founder.Grants);
        var events = await session.Events.FetchStreamAsync(command.Organisation.Value, token: TestContext.Current.CancellationToken);
        Assert.Single(events);
        await using var global = store.QuerySession();
        var account = await global.LoadAsync<Identity.IdentityAccount>(command.Founder.Value, TestContext.Current.CancellationToken);
        Assert.Single(account!.Memberships);
    }

    [Fact]
    public async Task InternalCommandMeetsTheSamePolicy()
    {
        using var founder = app.NewBrowser();
        using var provisioned = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Internal Ltd", ["founder"] = "Ivy" });
        var orgPath = provisioned.Headers.Location!.OriginalString;
        var page = await founder.Page(orgPath);
        await Ok(founder.Submit(page, "Add a member", new Dictionary<string, string> { ["name"] = "Mo" }));

        var tenant = orgPath["/orgs/".Length..];
        var store = app.Services.GetRequiredService<IDocumentStore>();
        await using var session = store.QuerySession(tenant);
        var mo = (await session.Query<MemberAccess>().ToListAsync(TestContext.Current.CancellationToken)).Single(m => m.DisplayName == "Mo");
        var chart = await session.Query<Organisations.OrganisationChart>().SingleAsync(TestContext.Current.CancellationToken);

        // A message sent inside the host, with no HTTP request, as a member who holds no grants.
        using var scope = app.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<Wolverine.IMessageBus>();
        await Assert.ThrowsAsync<Shared.AccessDeniedException>(() => bus.InvokeForTenantAsync(tenant,
            new Workforce.RegisterWorker(chart.Organisation, mo.Membership, Shared.WorkerId.New(), chart.Root.Id, "Mallory"),
            TestContext.Current.CancellationToken));
        await Assert.ThrowsAsync<Shared.AccessDeniedException>(() => bus.InvokeForTenantAsync(tenant,
            new GrantAccess(chart.Organisation, mo.Membership, mo.Membership, Shared.GrantId.New(), RoleCatalogue.Administrator.Id,
                AccessScope.Subtree(chart.Root.Id)), TestContext.Current.CancellationToken));
    }

    private async Task SignInAs(Browser browser, string name)
    {
        var home = await browser.Page("/");
        await Ok(browser.Submit(home, $"Sign in as {name}"));
    }

    private async Task<int> EventCount(string orgPath, string member)
    {
        var tenant = orgPath["/orgs/".Length..];
        var store = app.Services.GetRequiredService<IDocumentStore>();
        await using var session = store.QuerySession(tenant);
        var access = (await session.Query<MemberAccess>().ToListAsync(TestContext.Current.CancellationToken)).Single(m => m.DisplayName == member);
        return (await session.Events.FetchStreamAsync(access.Id.Value, token: TestContext.Current.CancellationToken)).Count;
    }
}
