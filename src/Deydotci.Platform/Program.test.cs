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
        var cookies = new System.Net.CookieContainer();
        var client = CreateDefaultClient(new Microsoft.AspNetCore.Mvc.Testing.Handlers.CookieContainerHandler(cookies));
        client.DefaultRequestHeaders.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        return new Browser(client, cookies);
    }

    public override async ValueTask DisposeAsync()
    {
        try { await base.DisposeAsync(); }
        finally { await postgres.DisposeAsync(); }
    }
}

public sealed class Browser(HttpClient client, System.Net.CookieContainer cookies) : IDisposable
{
    public string Cookie(string name) => cookies.GetCookies(client.BaseAddress!)[name]?.Value ?? "";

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
        await Ok(AddMember(founder, page, "Nadia"));
        await Ok(AddMember(founder, page, "Rob"));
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

    [Theory]
    [InlineData(Tenancy.StorageChoice.Shared)]
    [InlineData(Tenancy.StorageChoice.Dedicated)]
    public async Task InterruptedProvisioningFinishesOnRetryWithoutDuplicates(Tenancy.StorageChoice storage)
    {
        var cancel = TestContext.Current.CancellationToken;
        using var scope = app.Services.CreateScope();
        var provisioning = scope.ServiceProvider.GetRequiredService<Onboarding.OrganisationProvisioning>();
        var control = app.Services.GetRequiredService<Tenancy.IControlPlaneStore>();
        var request = await Onboarding.ProvisioningRequests.ClaimAsync(control, Onboarding.ProvisioningRequest.Create(Guid.NewGuid(),
            "identity:test", Shared.IdentityId.New(), $"Retry {storage} Ltd", "Ria", storage), cancel);
        var command = request.Command();

        // The first attempt stops after creating the tenant's streams, before the founder's identity is linked.
        await provisioning.PlaceAsync(request, cancel);
        await provisioning.ProvisionAsync(request, cancel);
        await using (var session = control.QuerySession())
            Assert.Equal(Tenancy.PlacementStatus.Provisioning,
                (await session.LoadAsync<Tenancy.OrganisationPlacement>(command.Organisation.Value, cancel))!.Status);

        // Two more complete runs finish the work once.
        await provisioning.RunAsync(request, cancel);
        var placement = await provisioning.RunAsync(request, cancel);
        Assert.True(placement.IsActive);
        Assert.Equal(storage == Tenancy.StorageChoice.Dedicated ? Tenancy.Placement.DedicatedDatabase(command.Organisation) : "shared",
            placement.DatabaseId);

        await AssertProvisionedOnce("/orgs/" + command.Organisation.ToTenantId());
        await using var global = control.QuerySession();
        Assert.NotNull(await global.LoadAsync<Identity.IdentityAccount>(command.Founder.Value, cancel));
        Assert.Equal(storage == Tenancy.StorageChoice.Dedicated ? 1 : 0, await DatabaseCount(Tenancy.Placement.DedicatedDatabase(command.Organisation)));
    }

    [Fact]
    public async Task DedicatedAndSharedRootsKeepTheirDataApart()
    {
        using var founder = app.NewBrowser();
        using var shared = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Shared Root", ["founder"] = "Sky", ["storage"] = "shared" });
        var sharedPath = Location(shared);
        using var dedicated = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Dedicated Root", ["storage"] = "dedicated" });
        var dedicatedPath = Location(dedicated);

        foreach (var (path, name) in new[] { (sharedPath, "Sasha"), (dedicatedPath, "Dara") })
        {
            var page = await founder.Page(path);
            await Ok(founder.Submit(page, "Register a worker", new Dictionary<string, string>
            {
                ["name"] = name, ["worker"] = Guid.NewGuid().ToString("N"),
            }));
        }

        Assert.Equal(["Sasha"], (await founder.Page(sharedPath)).QuerySelectorAll("table tbody tr td:first-child").Select(c => c.TextContent.Trim()));
        Assert.Equal(["Dara"], (await founder.Page(dedicatedPath)).QuerySelectorAll("table tbody tr td:first-child").Select(c => c.TextContent.Trim()));
        var home = await founder.Page("/");
        Assert.Contains("dedicated database", home.Body!.TextContent);

        // The dedicated organisation's rows are in its own database, and the shared database has none of them.
        var dedicatedId = Guid.ParseExact(dedicatedPath["/orgs/".Length..], "N");
        var prefix = "deydotci_";
        Assert.Equal(1, await DatabaseCount(Tenancy.Placement.DedicatedDatabase(new(dedicatedId))));
        Assert.Equal(1L, await Scalar(prefix + Tenancy.Placement.DedicatedDatabase(new(dedicatedId)),
            "select count(*) from public.mt_doc_workforcerecord"));
        Assert.Equal(0L, await Scalar(prefix + "shared",
            $"select count(*) from public.mt_doc_workforcerecord where tenant_id = '{dedicatedId:N}'"));
    }

    [Fact]
    public async Task OrganisationOpensOnlyOnceItIsActive()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var founder = app.NewBrowser();
        using (var first = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Gate One", ["founder"] = "Gil" }))
            Assert.Equal(HttpStatusCode.Found, first.StatusCode);
        var control = app.Services.GetRequiredService<Tenancy.IControlPlaneStore>();
        Identity.IdentityAccount gil;
        await using (var session = control.QuerySession())
            gil = (await session.Query<Identity.IdentityAccount>().ToListAsync(cancel)).Single(a => a.DisplayName == "Gil");

        // An attempt by the same signed-in founder stops before activation.
        var home = await founder.Page("/");
        var requestId = Guid.ParseExact(home.QuerySelector("input[name='request']")!.GetAttribute("value")!, "N");
        using var scope = app.Services.CreateScope();
        var provisioning = scope.ServiceProvider.GetRequiredService<Onboarding.OrganisationProvisioning>();
        var request = await Onboarding.ProvisioningRequests.ClaimAsync(control, Onboarding.ProvisioningRequest.Create(requestId,
            "bootstrap:" + BootstrapCookie(founder), gil.Identity, "Gate Two", "Gil", Tenancy.StorageChoice.Dedicated), cancel);
        await provisioning.PlaceAsync(request, cancel);
        await provisioning.ProvisionAsync(request, cancel);
        await provisioning.JoinAsync(request, cancel);
        var orgPath = "/orgs/" + request.Command().Organisation.ToTenantId();

        await Refused(HttpStatusCode.NotFound, founder.Get(orgPath));
        Assert.DoesNotContain("Gate Two", (await founder.Page("/")).Body!.TextContent);

        // Submitting the same form again finishes provisioning, and the organisation opens.
        using (var retry = await founder.Submit(home, "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Gate Two", ["storage"] = "dedicated" }))
            Assert.Equal(orgPath, Location(retry));
        await founder.Page(orgPath);
        await AssertProvisionedOnce(orgPath);
    }

    [Fact]
    public async Task NorthAdministratorSeesOnlyMembersAndGrantsWithinNorth()
    {
        using var founder = app.NewBrowser();
        using var provisioned = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Scoped Ltd", ["founder"] = "Ari" });
        var orgPath = provisioned.Headers.Location!.OriginalString;
        var page = await founder.Page(orgPath);
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string> { ["name"] = "North" }));
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string> { ["name"] = "South" }));
        page = await founder.Page(orgPath);
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string>
        {
            ["name"] = "North East", ["parent"] = OptionValue(page, "Add a unit", "parent", "North"),
        }));
        foreach (var name in new[] { "Nina", "Sol", "Mae", "Uma" })
            await Ok(AddMember(founder, page, name));

        page = await founder.Page(orgPath);
        string Unit(string name) => OptionValue(page, "Grant access", "unit", name);
        string Who(string name) => OptionValue(page, "Grant access", "member", name);
        async Task Grant(string member, string role, string unit, string scope) =>
            await Ok(founder.Submit(page, "Grant access", new Dictionary<string, string>
            {
                ["member"] = Who(member), ["role"] = role, ["unit"] = Unit(unit), ["scope"] = scope,
                ["grant"] = Guid.NewGuid().ToString("N"),
            }));
        await Grant("Nina", "administrator", "North", "subtree");
        await Grant("Sol", "workforce-reader", "South", "subtree");
        await Grant("Mae", "workforce-reader", "North East", "only");
        await Grant("Mae", "workforce-editor", "South", "subtree");

        using var nina = app.NewBrowser();
        await SignInAs(nina, "Nina");
        page = await nina.Page(orgPath);

        Assert.Equal(["Mae", "Uma"], page.QuerySelectorAll(".member-name").Select(e => e.TextContent.Trim()));
        var picker = page.QuerySelectorAll("form").Single(f => f.GetAttribute("aria-label") == "Grant access");
        Assert.Equal(["Mae", "Uma"], picker.QuerySelectorAll("select[name='member'] option").Select(o => o.TextContent.Trim()));
        Assert.Equal(["North", "North East"], picker.QuerySelectorAll("select[name='unit'] option")
            .Select(o => o.TextContent.Trim().TrimStart('·', ' ')));
        Assert.Equal(["Revoke Workforce reader from Mae"], page.QuerySelectorAll("form")
            .Select(f => f.GetAttribute("aria-label")).Where(label => label!.StartsWith("Revoke")));
        Assert.DoesNotContain("Sol", page.Body!.TextContent);
        Assert.DoesNotContain("South", page.QuerySelector(".member")!.ParentElement!.TextContent);
    }

    [Fact]
    public async Task ProvisioningFormRetryReturnsTheSameOrganisation()
    {
        using var visitor = app.NewBrowser();
        var home = await visitor.Page("/");
        var fields = new Dictionary<string, string> { ["name"] = "Retry Form Ltd", ["founder"] = "Rhi" };

        string first, second;
        using (var response = await visitor.Submit(home, "Provision a root organisation", fields)) first = Location(response);
        using (var response = await visitor.Submit(home, "Provision a root organisation", fields)) second = Location(response);
        Assert.Equal(first, second);
        await AssertProvisionedOnce(first);

        // The same form with other inputs is refused, and creates nothing.
        await Refused(HttpStatusCode.BadRequest, visitor.Submit(home, "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Another Ltd", ["founder"] = "Rhi" }));

        // Two concurrent submissions of one form provision one organisation.
        using var racer = app.NewBrowser();
        home = await racer.Page("/");
        fields = new Dictionary<string, string> { ["name"] = "Race Ltd", ["founder"] = "Rex" };
        var responses = await Task.WhenAll(
            racer.Submit(home, "Provision a root organisation", fields),
            racer.Submit(home, "Provision a root organisation", fields));
        var locations = responses.Select(Location).Distinct().ToArray();
        foreach (var response in responses) response.Dispose();
        await AssertProvisionedOnce(Assert.Single(locations));
    }

    [Fact]
    public async Task ConcurrentJoinsToTwoRootsKeepBothMemberships()
    {
        using var founder = app.NewBrowser();
        using (var first = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "First Root", ["founder"] = "Jo" }))
            Assert.Equal(HttpStatusCode.Found, first.StatusCode);

        var homes = await Task.WhenAll(founder.Page("/"), founder.Page("/"));
        var responses = await Task.WhenAll(
            founder.Submit(homes[0], "Provision a root organisation", new Dictionary<string, string> { ["name"] = "Second Root" }),
            founder.Submit(homes[1], "Provision a root organisation", new Dictionary<string, string> { ["name"] = "Third Root" }));
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.Found, response.StatusCode);
            response.Dispose();
        }

        var names = (await founder.Page("/")).QuerySelectorAll(".list-link").Select(a => a.TextContent.Trim()).Order().ToArray();
        Assert.Equal(["First Root", "Second Root", "Third Root"], names);
    }

    [Fact]
    public async Task WorkerListAndOverviewShareTheSamePage()
    {
        using var scope = app.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<Wolverine.IMessageBus>();
        var cancel = TestContext.Current.CancellationToken;
        var provision = await Provision("Paging Ltd", "Pia");
        var tenant = provision.Organisation.ToTenantId();
        var org = provision.Organisation;
        var admin = provision.FounderMembership;
        var north = Shared.OrganisationUnitId.New();
        var south = Shared.OrganisationUnitId.New();
        await bus.InvokeForTenantAsync(tenant, new Onboarding.AddUnit(org, admin, north, provision.RootUnit, "North"), cancel);
        await bus.InvokeForTenantAsync(tenant, new Onboarding.AddUnit(org, admin, south, provision.RootUnit, "South"), cancel);
        for (var i = 0; i < 30; i++)
            await bus.InvokeForTenantAsync(tenant, new Workforce.RegisterWorker(org, admin, Shared.WorkerId.New(), north, "Same Name"), cancel);
        for (var i = 0; i < 2; i++)
            await bus.InvokeForTenantAsync(tenant, new Workforce.RegisterWorker(org, admin, Shared.WorkerId.New(), south, "Same Name"), cancel);

        var reader = Shared.MembershipId.New();
        var idle = Shared.MembershipId.New();
        await bus.InvokeForTenantAsync(tenant, new AddMember(org, admin, reader, Shared.IdentityId.New(), "Rae"), cancel);
        await bus.InvokeForTenantAsync(tenant, new AddMember(org, admin, idle, Shared.IdentityId.New(), "Ian"), cancel);
        await bus.InvokeForTenantAsync(tenant, new GrantAccess(org, admin, reader, Shared.GrantId.New(), RoleCatalogue.WorkforceReader.Id,
            AccessScope.Subtree(north)), cancel);

        async Task<(Workforce.WorkerPage List, Workforce.WorkerPage Overview)> Both(Shared.MembershipId actor, int page) => (
            await bus.InvokeForTenantAsync<Workforce.WorkerPage>(tenant, new Workforce.ListWorkers(org, actor, page), cancel),
            (await bus.InvokeForTenantAsync<Web.OrganisationOverview>(tenant, new Web.GetOrganisationOverview(org, actor, page), cancel)).Workers);

        // Empty scope: nothing, in both.
        var (emptyList, emptyOverview) = await Both(idle, 1);
        Assert.Equal(0, emptyList.Total);
        Assert.Equal(emptyList.Rows, emptyOverview.Rows);
        Assert.Equal(emptyList.Total, emptyOverview.Total);

        // Partial scope, with one name on two pages: the same rows and totals, and no row on both pages.
        var (list1, overview1) = await Both(reader, 1);
        var (list2, overview2) = await Both(reader, 2);
        Assert.Equal(30, list1.Total);
        Assert.Equal(list1.Total, overview1.Total);
        Assert.Equal(list1.Rows, overview1.Rows);
        Assert.Equal(list2.Rows, overview2.Rows);
        Assert.Equal(30, list1.Rows.Concat(list2.Rows).Select(r => r.Worker).Distinct().Count());
        Assert.All(list1.Rows.Concat(list2.Rows), row => Assert.Equal(north, row.Unit));
    }

    [Fact]
    public async Task InternalCommandMeetsTheSamePolicy()
    {
        using var founder = app.NewBrowser();
        using var provisioned = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Internal Ltd", ["founder"] = "Ivy" });
        var orgPath = provisioned.Headers.Location!.OriginalString;
        var page = await founder.Page(orgPath);
        await Ok(AddMember(founder, page, "Mo"));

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

    [Fact]
    public async Task GrantFormDatesAndScheduledAuthorityMeetTheRules()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var founder = app.NewBrowser();
        using var provisioned = await founder.Submit(await founder.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = "Dates Ltd", ["founder"] = "Dot" });
        var orgPath = provisioned.Headers.Location!.OriginalString;
        var page = await founder.Page(orgPath);
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string> { ["name"] = "North" }));
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string> { ["name"] = "South" }));
        await Ok(AddMember(founder, page, "Fay"));
        await Ok(AddMember(founder, page, "Ray"));
        page = await founder.Page(orgPath);
        var north = OptionValue(page, "Grant access", "unit", "North");
        var south = OptionValue(page, "Grant access", "unit", "South");
        var fay = OptionValue(page, "Grant access", "member", "Fay");
        var ray = OptionValue(page, "Grant access", "member", "Ray");
        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var yesterday = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-dd");
        Dictionary<string, string> Grant(string member, string role, string unit, string from = "") => new()
        {
            ["member"] = member, ["role"] = role, ["unit"] = unit, ["scope"] = "subtree", ["from"] = from,
            ["grant"] = Guid.NewGuid().ToString("N"),
        };

        // A start date of yesterday is refused and appends nothing. Today means now.
        var events = await EventCount(orgPath, "Ray");
        await Refused(HttpStatusCode.BadRequest, founder.Submit(page, "Grant access", Grant(ray, "workforce-reader", north, yesterday)));
        Assert.Equal(events, await EventCount(orgPath, "Ray"));
        await Ok(founder.Submit(page, "Grant access", Grant(ray, "workforce-reader", north, today)));
        Assert.Equal(events + 1, await EventCount(orgPath, "Ray"));

        // Fay administers South now, and North only from next month.
        await Ok(founder.Submit(page, "Grant access", Grant(fay, "administrator", south)));
        await Ok(founder.Submit(page, "Grant access", Grant(fay, "administrator", north, DateTime.UtcNow.AddDays(31).ToString("yyyy-MM-dd"))));

        // Fay can't use the North authority early, through the form or through an internal message.
        using var delegate_ = app.NewBrowser();
        await SignInAs(delegate_, "Fay");
        events = await EventCount(orgPath, "Ray");
        await Refused(HttpStatusCode.Forbidden, delegate_.Post($"{orgPath}/grants",
            Grant(ray, "workforce-reader", north, DateTime.UtcNow.AddDays(40).ToString("yyyy-MM-dd"))));

        var tenant = orgPath["/orgs/".Length..];
        var store = app.Services.GetRequiredService<IDocumentStore>();
        await using var session = store.QuerySession(tenant);
        var members = await session.Query<MemberAccess>().ToListAsync(cancel);
        var chart = await session.Query<Organisations.OrganisationChart>().SingleAsync(cancel);
        using var scope = app.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<Wolverine.IMessageBus>();
        await Assert.ThrowsAsync<Shared.AccessDeniedException>(() => bus.InvokeForTenantAsync(tenant,
            new GrantAccess(chart.Organisation, members.Single(m => m.DisplayName == "Fay").Membership,
                members.Single(m => m.DisplayName == "Ray").Membership, Shared.GrantId.New(), RoleCatalogue.WorkforceReader.Id,
                AccessScope.Subtree(Shared.OrganisationUnitId.From(Guid.ParseExact(north, "N"))), DateTimeOffset.UtcNow.AddDays(40)), cancel));
        Assert.Equal(events, await EventCount(orgPath, "Ray"));
    }

    [Fact]
    public async Task MemberQueryInPostgresMatchesTheDirectoryRule()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var scope = app.Services.CreateScope();
        var bus = scope.ServiceProvider.GetRequiredService<Wolverine.IMessageBus>();
        var provision = await Provision("Directory Ltd", "Dee");
        var tenant = provision.Organisation.ToTenantId();
        var org = provision.Organisation;
        var admin = provision.FounderMembership;
        var north = Shared.OrganisationUnitId.New();
        var south = Shared.OrganisationUnitId.New();
        await bus.InvokeForTenantAsync(tenant, new Onboarding.AddUnit(org, admin, north, provision.RootUnit, "North"), cancel);
        await bus.InvokeForTenantAsync(tenant, new Onboarding.AddUnit(org, admin, south, provision.RootUnit, "South"), cancel);

        var past = DateTimeOffset.UtcNow.AddDays(-30);
        var store = app.Services.GetRequiredService<IDocumentStore>();
        async Task<Shared.MembershipId> Member(string name, params (Shared.OrganisationUnitId Unit, Shared.EffectivePeriod Period, bool Revoked)[] grants)
        {
            var id = Shared.MembershipId.New();
            await using var session = store.LightweightSession(tenant);
            var events = new List<object> { new MembershipStarted(id, Shared.IdentityId.New(), name, admin, past) };
            foreach (var (unit, period, revoked) in grants)
            {
                var grant = Shared.GrantId.New();
                events.Add(new AccessGranted(id, grant, RoleCatalogue.WorkforceReader.Id, AccessScope.Subtree(unit), period, admin, past));
                if (revoked) events.Add(new AccessRevoked(id, grant, admin, past.AddDays(1)));
            }
            session.Events.StartStream<MemberAccess>(id.Value, [.. events]);
            await session.SaveChangesAsync(cancel);
            return id;
        }

        var nina = await Member("Nina");
        await bus.InvokeForTenantAsync(tenant, new GrantAccess(org, admin, nina, Shared.GrantId.New(), RoleCatalogue.Administrator.Id,
            AccessScope.Subtree(north)), cancel);
        await Member("Expired South", (south, new(past, past.AddDays(2)), false));
        await Member("Revoked South", (south, new(past), true));
        await Member("Future South", (south, new(DateTimeOffset.UtcNow.AddDays(10)), false));
        await Member("Live South", (south, new(past), false));
        await Member("Revoked North", (north, new(past), true), (south, new(past), false));
        await Member("Expired North", (north, new(past, past.AddDays(2)), false), (south, new(past), false));
        await Member("Future North", (north, new(DateTimeOffset.UtcNow.AddDays(10)), false));

        await using var query = store.QuerySession(tenant);
        var all = await query.Query<MemberAccess>().ToListAsync(cancel);
        var chart = await query.Query<Organisations.OrganisationChart>().SingleAsync(cancel);
        var actor = all.Single(m => m.Id == nina);
        var now = DateTimeOffset.UtcNow;
        var expected = MemberDirectory.Visible(actor, chart, all, now).Select(m => m.DisplayName).ToArray();
        var planned = (await query.QueryByPlanAsync(new ReadMemberDirectory(chart, actor, now), cancel)).Select(m => m.DisplayName).ToArray();

        Assert.Equal(expected, planned);
        Assert.Equal(["Expired North", "Expired South", "Future North", "Revoked North", "Revoked South"], planned);
    }

    /// <summary>Provisions a shared root through the control plane, as the HTTP endpoint does.</summary>
    private async Task<Onboarding.ProvisionOrganisation> Provision(string name, string founder)
    {
        using var scope = app.Services.CreateScope();
        var control = app.Services.GetRequiredService<Tenancy.IControlPlaneStore>();
        var request = await Onboarding.ProvisioningRequests.ClaimAsync(control, Onboarding.ProvisioningRequest.Create(Guid.NewGuid(),
            "identity:test", Shared.IdentityId.New(), name, founder, Tenancy.StorageChoice.Shared), TestContext.Current.CancellationToken);
        await scope.ServiceProvider.GetRequiredService<Onboarding.OrganisationProvisioning>().RunAsync(request, TestContext.Current.CancellationToken);
        return request.Command();
    }

    private string ServerConnection => app.Services.GetRequiredService<Tenancy.TenantDatabaseOptions>().ServerConnectionString;

    private async Task<long> DatabaseCount(string databaseId) =>
        (long)(await Scalar(null, $"select count(*) from pg_database where datname = 'deydotci_{databaseId}'"))!;

    private async Task<object?> Scalar(string? database, string sql)
    {
        var builder = new Npgsql.NpgsqlConnectionStringBuilder(ServerConnection);
        if (database is not null) builder.Database = database;
        await using var connection = new Npgsql.NpgsqlConnection(builder.ConnectionString);
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = new Npgsql.NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }

    private static string BootstrapCookie(Browser browser) => browser.Cookie("deydotci.bootstrap");

    /// <summary>Submits the add-member form with fresh IDs, as a new rendering of the page would.</summary>
    private static Task<HttpResponseMessage> AddMember(Browser browser, IHtmlDocument page, string name) =>
        browser.Submit(page, "Add a member", new Dictionary<string, string>
        {
            ["name"] = name, ["membership"] = Guid.NewGuid().ToString("N"), ["identity"] = Guid.NewGuid().ToString("N"),
        });

    private static string Location(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        return response.Headers.Location!.OriginalString;
    }

    /// <summary>Checks that the organisation has one chart event, one member with one grant, and one identity link.</summary>
    private async Task AssertProvisionedOnce(string orgPath)
    {
        var tenant = orgPath["/orgs/".Length..];
        var organisation = Guid.ParseExact(tenant, "N");
        var store = app.Services.GetRequiredService<IDocumentStore>();
        await using var session = store.QuerySession(tenant);
        var founder = Assert.Single(await session.Query<MemberAccess>().ToListAsync(TestContext.Current.CancellationToken));
        Assert.Single(founder.Grants);
        Assert.Single(await session.Events.FetchStreamAsync(organisation, token: TestContext.Current.CancellationToken));
        await using var global = app.Services.GetRequiredService<Tenancy.IControlPlaneStore>().QuerySession();
        Assert.Single(await global.Query<Identity.IdentityMembership>()
            .Where(link => link.OrganisationKey == organisation).ToListAsync(TestContext.Current.CancellationToken));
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
