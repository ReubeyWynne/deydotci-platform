using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Deydotci.Platform.Access;
using Deydotci.Platform.Api;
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
            .UseSetting("Wolverine:Solo", "true")
            .UseSetting("Logging:LogLevel:Default", "Critical")
            .WithPagesOnTestServer();

    public Browser NewBrowser() => Browser.For(this);

    public override async ValueTask DisposeAsync()
    {
        try { await base.DisposeAsync(); }
        finally { await postgres.DisposeAsync(); }
    }
}

public sealed class Browser(HttpClient client, System.Net.CookieContainer cookies) : IDisposable
{
    /// <summary>A browser-like client with its own cookies, which doesn't follow redirects.</summary>
    public static Browser For(WebApplicationFactory<Program> app)
    {
        var cookies = new System.Net.CookieContainer();
        var client = app.CreateDefaultClient(new Microsoft.AspNetCore.Mvc.Testing.Handlers.CookieContainerHandler(cookies));
        client.DefaultRequestHeaders.Add("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        return new Browser(client, cookies);
    }

    /// <summary>
    /// Submits the provisioning form and follows the progress page until the root opens. Returns the root's path.
    /// </summary>
    public async Task<string> Provision(IHtmlDocument home, IDictionary<string, string> values)
    {
        using var accepted = await Submit(home, "Provision a root organisation", values);
        var progress = accepted.Headers.Location?.OriginalString ?? "";
        Assert.True(accepted.StatusCode == HttpStatusCode.Found && progress.StartsWith("/provisioning/"),
            $"Expected the progress page but got {(int)accepted.StatusCode}: {await accepted.Content.ReadAsStringAsync(Cancel)}");
        return await Opened(progress);
    }

    /// <summary>Polls a progress page until it redirects to the root.</summary>
    public async Task<string> Opened(string progress)
    {
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            using var response = await client.GetAsync(progress, Cancel);
            if (response.StatusCode == HttpStatusCode.Found && response.Headers.Location!.OriginalString.StartsWith("/orgs/"))
                return response.Headers.Location.OriginalString;
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{progress} answered {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Cancel)}");
            Assert.True(DateTime.UtcNow < deadline, $"{progress} didn't open within 30 seconds.");
            await Task.Delay(100, Cancel);
        }
    }

    public string Cookie(string name) => cookies.GetCookies(client.BaseAddress!)[name]?.Value ?? "";

    public void SetCookie(string name, string value) => cookies.GetCookies(client.BaseAddress!)[name]!.Value = value;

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

/// <summary>
/// The board examples through the pages, the API and PostgreSQL. Requests hide the handlers, so each test names what it exercises.
/// Every test provisions its root through the saga, so the class names the provisioning path.
/// </summary>
[Verifies(typeof(SessionEndpoints)), Verifies(typeof(ProvisioningEndpoints)), Verifies(typeof(OrganisationEndpoints)), Verifies(typeof(AccessEndpoints)), Verifies(typeof(WorkforceEndpoints)), Verifies(typeof(DevelopmentEndpoints))]
[Verifies(typeof(MemberLookup), nameof(MemberLookup.FindAsync)), Verifies(typeof(MemberLookup), nameof(MemberLookup.AccountAsync)), Verifies(typeof(MemberLookup), nameof(MemberLookup.MembershipsAsync))]
[Verifies(typeof(MemberAuthorization), nameof(MemberAuthorization.HandleAsync))]
[Verifies(typeof(Onboarding.ProvisioningSaga), nameof(Onboarding.ProvisioningSaga.Start)), Verifies(typeof(Onboarding.ProvisioningSaga), nameof(Onboarding.ProvisioningSaga.Handle))]
[Verifies(typeof(Onboarding.ProvisioningStepHandler), nameof(Onboarding.ProvisioningStepHandler.Handle))]
[Verifies(typeof(Onboarding.ProvisionOrganisationHandler), nameof(Onboarding.ProvisionOrganisationHandler.Handle))]
[Verifies(typeof(Identity.JoinOrganisationHandler), nameof(Identity.JoinOrganisationHandler.Handle))]
[Verifies(typeof(ConfirmMembershipHandler), nameof(ConfirmMembershipHandler.Handle))]
[Verifies(typeof(Tenancy.TenantDatabases))]
[Verifies(typeof(Tenancy.PlacementStartup), nameof(Tenancy.PlacementStartup.StartAsync))]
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

    [Fact, Verifies(typeof(Onboarding.AddUnitHandler), nameof(Onboarding.AddUnitHandler.Handle)), Verifies(typeof(Workforce.RegisterWorkerHandler), nameof(Workforce.RegisterWorkerHandler.Handle)), Verifies(typeof(GrantAccessHandler), nameof(GrantAccessHandler.Handle)), Verifies(typeof(RevokeAccessHandler), nameof(RevokeAccessHandler.Handle)), Verifies(typeof(Workforce.ExportWorkersHandler), nameof(Workforce.ExportWorkersHandler.Handle)), Verifies(typeof(Workforce.GetWorkerHandler), nameof(Workforce.GetWorkerHandler.Handle)), Verifies(typeof(Workforce.ListWorkersHandler), nameof(Workforce.ListWorkersHandler.Handle))]
    public async Task FoundingAdministratorDelegatesNorthAndRevokesIt()
    {
        using var founder = app.NewBrowser();

        // Provision a shared root organisation and become its founding administrator.
        var home = await founder.Page("/");
        var orgPath = await founder.Provision(home, new Dictionary<string, string> { ["name"] = "Acme", ["founder"] = "Ada" });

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
        page = await founder.Page(orgPath + "/workers");
        foreach (var (name, unit) in new[] { ("Nell", "North"), ("Ned", "North East"), ("Sam", "South") })
            await Ok(founder.Submit(page, "Register a worker", new Dictionary<string, string>
            {
                ["name"] = name, ["unit"] = OptionValue(page, "Register a worker", "unit", unit),
                ["worker"] = Guid.NewGuid().ToString("N"),
            }));

        // Invite a second administrator and a reader.
        page = await founder.Page(orgPath + "/members");
        await Ok(AddMember(founder, page, "Nadia"));
        await Ok(AddMember(founder, page, "Rob"));
        page = await founder.Page(orgPath + "/members");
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
        page = await delegate_.Page(orgPath + "/members");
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
        page = await reader.Page(orgPath + "/workers");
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
        var founderPage = await founder.Page(orgPath + "/workers");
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
        page = await delegate_.Page(orgPath + "/members");
        var revoke = page.QuerySelectorAll("form").Single(f => f.GetAttribute("aria-label") == "Revoke Workforce reader from Rob");
        await Ok(delegate_.Post(revoke.GetAttribute("action")!, revoke.QuerySelectorAll("input[name]")
            .ToDictionary(i => i.GetAttribute("name")!, i => i.GetAttribute("value")!)));
        await Refused(HttpStatusCode.Forbidden, reader.Get($"{orgPath}/workers.csv"));
        await Refused(HttpStatusCode.Forbidden, reader.Get(nellLink));
        page = await reader.Page(orgPath + "/workers");
        Assert.Equal("Records you can read: 0", page.QuerySelector(".total")!.TextContent.Trim());
    }

    [Fact, Verifies(typeof(Tenancy.TenantDatabases), nameof(Tenancy.TenantDatabases.PrepareAsync)), Verifies(typeof(Workforce.RegisterWorkerHandler), nameof(Workforce.RegisterWorkerHandler.Handle))]
    public async Task DedicatedAndSharedRootsKeepTheirDataApart()
    {
        using var founder = app.NewBrowser();
        var sharedPath = await founder.Provision(await founder.Page("/"),
            new Dictionary<string, string> { ["name"] = "Shared Root", ["founder"] = "Sky", ["storage"] = "shared" });
        var dedicatedPath = await founder.Provision(await founder.Page("/"),
            new Dictionary<string, string> { ["name"] = "Dedicated Root", ["storage"] = "dedicated" });

        foreach (var (path, name) in new[] { (sharedPath, "Sasha"), (dedicatedPath, "Dara") })
        {
            var page = await founder.Page(path + "/workers");
            await Ok(founder.Submit(page, "Register a worker", new Dictionary<string, string>
            {
                ["name"] = name, ["worker"] = Guid.NewGuid().ToString("N"),
            }));
        }

        Assert.Equal(["Sasha"], (await founder.Page(sharedPath + "/workers")).QuerySelectorAll("table tbody tr td:first-child").Select(c => c.TextContent.Trim()));
        Assert.Equal(["Dara"], (await founder.Page(dedicatedPath + "/workers")).QuerySelectorAll("table tbody tr td:first-child").Select(c => c.TextContent.Trim()));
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

    [Fact, Verifies(typeof(ReadMemberDirectory), nameof(ReadMemberDirectory.Fetch)), Verifies(typeof(GrantAccessHandler), nameof(GrantAccessHandler.Handle)), Verifies(typeof(ListMembersHandler), nameof(ListMembersHandler.Handle))]
    public async Task NorthAdministratorSeesOnlyMembersAndGrantsWithinNorth()
    {
        using var founder = app.NewBrowser();
        var orgPath = await founder.Provision(await founder.Page("/"), new Dictionary<string, string> { ["name"] = "Scoped Ltd", ["founder"] = "Ari" });
        var page = await founder.Page(orgPath);
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string> { ["name"] = "North" }));
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string> { ["name"] = "South" }));
        page = await founder.Page(orgPath);
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string>
        {
            ["name"] = "North East", ["parent"] = OptionValue(page, "Add a unit", "parent", "North"),
        }));
        page = await founder.Page(orgPath + "/members");
        foreach (var name in new[] { "Nina", "Sol", "Mae", "Uma" })
            await Ok(AddMember(founder, page, name));

        page = await founder.Page(orgPath + "/members");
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
        page = await nina.Page(orgPath + "/members");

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

    [Fact, Verifies(typeof(Onboarding.ProvisioningRequest), nameof(Onboarding.ProvisioningRequest.IsRetryOf)), Verifies(typeof(Onboarding.ProvisioningRequest), nameof(Onboarding.ProvisioningRequest.BelongsTo))]
    public async Task ProvisioningFormRetryReturnsTheSameOrganisation()
    {
        using var visitor = app.NewBrowser();
        var home = await visitor.Page("/");
        var fields = new Dictionary<string, string> { ["name"] = "Retry Form Ltd", ["founder"] = "Rhi" };

        string first, second;
        using (var response = await visitor.Submit(home, "Provision a root organisation", fields)) first = Location(response);
        using (var response = await visitor.Submit(home, "Provision a root organisation", fields)) second = Location(response);
        Assert.Equal(first, second);
        var orgPath = await visitor.Opened(first);
        await AssertProvisionedOnce(app.Services, orgPath);

        // A late repeat, after the root is active, opens the same root.
        using (var late = await visitor.Submit(home, "Provision a root organisation", fields)) Assert.Equal(first, Location(late));
        Assert.Equal(orgPath, await visitor.Opened(first));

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
        await AssertProvisionedOnce(app.Services, await racer.Opened(Assert.Single(locations)));
    }

    [Theory, Verifies(typeof(Onboarding.Provisioning), nameof(Onboarding.Provisioning.Validate)), Verifies(typeof(Shared.DisplayName), nameof(Shared.DisplayName.Validate))]
    [InlineData("   ", "Val", "dedicated")]
    [InlineData("Valid Ltd", "", "dedicated")]
    [InlineData("Valid Ltd", "Val", "3")]
    public async Task RejectedFormAllocatesNothing(string name, string founder, string storage)
    {
        var cancel = TestContext.Current.CancellationToken;
        var control = app.Services.GetRequiredService<Tenancy.IControlPlaneStore>();
        async Task<(int Requests, int Placements, int Sagas, long Databases)> Counts()
        {
            await using var session = control.QuerySession();
            return ((await session.Query<Onboarding.ProvisioningRequest>().ToListAsync(cancel)).Count,
                (await session.Query<Tenancy.OrganisationPlacement>().ToListAsync(cancel)).Count,
                (await session.Query<Onboarding.ProvisioningSaga>().ToListAsync(cancel)).Count,
                (long)(await Scalar(null, "select count(*) from pg_database where datname like 'deydotci_org_%'"))!);
        }

        var before = await Counts();
        using var visitor = app.NewBrowser();
        await Refused(HttpStatusCode.BadRequest, visitor.Submit(await visitor.Page("/"), "Provision a root organisation",
            new Dictionary<string, string> { ["name"] = name, ["founder"] = founder, ["storage"] = storage }));
        Assert.Equal(before, await Counts());
    }

    [Fact, Verifies(typeof(Identity.IdentityMembership), nameof(Identity.IdentityMembership.DecideConfirm))]
    public async Task ConcurrentJoinsToTwoRootsKeepBothMemberships()
    {
        using var founder = app.NewBrowser();
        await founder.Provision(await founder.Page("/"), new Dictionary<string, string> { ["name"] = "First Root", ["founder"] = "Jo" });

        var homes = await Task.WhenAll(founder.Page("/"), founder.Page("/"));
        await Task.WhenAll(
            founder.Provision(homes[0], new Dictionary<string, string> { ["name"] = "Second Root" }),
            founder.Provision(homes[1], new Dictionary<string, string> { ["name"] = "Third Root" }));

        var names = (await founder.Page("/")).QuerySelectorAll(".list-link").Select(a => a.TextContent.Trim()).Order().ToArray();
        Assert.Equal(["First Root", "Second Root", "Third Root"], names);
    }

    [Fact, Verifies(typeof(Identity.ReserveMembershipHandler), nameof(Identity.ReserveMembershipHandler.Handle)), Verifies(typeof(AddMemberHandler), nameof(AddMemberHandler.Handle)), Verifies(typeof(Delegation), nameof(Delegation.AddMember))]
    public async Task ConflictingJoinOfOneIdentityLeavesNoOrphanedMember()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var founder = app.NewBrowser();
        var orgPath = await founder.Provision(await founder.Page("/"), new Dictionary<string, string> { ["name"] = "Joins Ltd", ["founder"] = "Jem" });
        var page = await founder.Page(orgPath + "/members");
        var identity = Guid.NewGuid().ToString("N");
        Dictionary<string, string> Join(string name) => new()
        {
            ["name"] = name, ["membership"] = Guid.NewGuid().ToString("N"), ["identity"] = identity,
        };

        // The same identity with a second membership is refused before the tenant changes.
        await Ok(founder.Submit(page, "Add a member", Join("Kit")));
        await Refused(HttpStatusCode.BadRequest, founder.Submit(page, "Add a member", Join("Kit again")));
        Assert.Equal(2, await MemberCount(orgPath));

        // Of two concurrent joins of a new identity, one wins and the other leaves nothing behind.
        identity = Guid.NewGuid().ToString("N");
        var responses = await Task.WhenAll(
            founder.Submit(page, "Add a member", Join("Lee")),
            founder.Submit(page, "Add a member", Join("Lee")));
        Assert.Equal([HttpStatusCode.Found, HttpStatusCode.BadRequest], responses.Select(r => r.StatusCode).Order());
        foreach (var response in responses) response.Dispose();
        Assert.Equal(3, await MemberCount(orgPath));

        // Both joined members are linked, so the founder sees each of them once.
        page = await founder.Page(orgPath + "/members");
        Assert.Equal(["Kit", "Lee"], page.QuerySelectorAll(".member-name").Select(e => e.TextContent.Trim()).Order());
    }

    [Fact, Verifies(typeof(Shared.DisplayName), nameof(Shared.DisplayName.Validate)), Verifies(typeof(Identity.ReserveMembershipHandler), nameof(Identity.ReserveMembershipHandler.Handle)), Verifies(typeof(AddMemberHandler), nameof(AddMemberHandler.Handle))]
    public async Task RejectedMemberNameReservesNothing()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var founder = app.NewBrowser();
        var orgPath = await founder.Provision(await founder.Page("/"), new Dictionary<string, string> { ["name"] = "Names Ltd", ["founder"] = "Nat" });
        var page = await founder.Page(orgPath + "/members");
        var identity = Guid.NewGuid();
        Dictionary<string, string> Join(string name) => new()
        {
            ["name"] = name, ["membership"] = Guid.NewGuid().ToString("N"), ["identity"] = identity.ToString("N"),
        };
        async Task<Identity.IdentityMembership[]> Links()
        {
            await using var global = app.Services.GetRequiredService<Tenancy.IControlPlaneStore>().QuerySession();
            return [.. await global.Query<Identity.IdentityMembership>().Where(link => link.IdentityKey == identity).ToListAsync(cancel)];
        }

        // A blank name is refused before the identity is reserved or a membership stream starts.
        await Refused(HttpStatusCode.BadRequest, founder.Submit(page, "Add a member", Join("   ")));
        Assert.Empty(await Links());
        Assert.Equal(1, await MemberCount(orgPath));

        // The corrected form, with a fresh membership ID, adds exactly one confirmed member.
        await Ok(founder.Submit(page, "Add a member", Join("Noor")));
        Assert.True(Assert.Single(await Links()).Confirmed);
        Assert.Equal(2, await MemberCount(orgPath));
        Assert.Equal(["Noor"], (await founder.Page(orgPath + "/members")).QuerySelectorAll(".member-name").Select(e => e.TextContent.Trim()));
    }

    [Fact, Verifies(typeof(Workforce.ListWorkersHandler), nameof(Workforce.ListWorkersHandler.Handle)), Verifies(typeof(Workforce.ReadWorkerPage), nameof(Workforce.ReadWorkerPage.Fetch)), Verifies(typeof(ListMembersHandler), nameof(ListMembersHandler.Handle))]
    public async Task ListsOfWorkersAndMembersArePagedWithinTheViewersScope()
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

        Task<Workforce.WorkerPage> Workers(Shared.MembershipId actor, int page) =>
            bus.InvokeForTenantAsync<Workforce.WorkerPage>(tenant, new Workforce.ListWorkers(org, actor, page), cancel);

        // An empty scope shows nothing, and no total that gives the others away.
        var none = await Workers(idle, 1);
        Assert.Equal((0, 0), (none.Total, none.Rows.Count()));

        // Within part of the organisation, one name fills two pages. No row is on both.
        var workers = new[] { await Workers(reader, 1), await Workers(reader, 2) };
        Assert.All(workers, page => Assert.Equal((30, 2), (page.Total, page.PageCount)));
        Assert.Equal(30, workers.SelectMany(page => page.Rows).Select(row => row.Worker).Distinct().Count());
        Assert.All(workers.SelectMany(page => page.Rows), row => Assert.Equal(north, row.Unit));

        // Members are paged in the same way. A page past the end is the last one.
        for (var i = 0; i < 30; i++)
            await bus.InvokeForTenantAsync(tenant, new AddMember(org, admin, Shared.MembershipId.New(), Shared.IdentityId.New(), "Same Name"), cancel);
        await using (var session = app.Services.GetRequiredService<IDocumentStore>().LightweightSession(tenant))
        {
            // The join workflow links each member. This test sends the tenant's own command alone.
            foreach (var member in (await session.Query<MemberAccess>().ToListAsync(cancel)).Where(member => !member.Linked))
                session.Events.Append(member.Id.Value, new MembershipLinked(member.Id, DateTimeOffset.UtcNow));
            await session.SaveChangesAsync(cancel);
        }
        Task<MemberPage> Members(int page) => bus.InvokeForTenantAsync<MemberPage>(tenant, new ListMembers(org, admin, page), cancel);
        var members = new[] { await Members(1), await Members(2) };
        Assert.All(members, page => Assert.Equal((32, 2), (page.Total, page.PageCount)));
        Assert.Equal(32, members.SelectMany(page => page.Rows).Select(row => row.Membership).Distinct().Count());
        Assert.Equal(2, (await Members(99)).Page);
    }

    [Fact, Verifies(typeof(Workforce.RegisterWorkerHandler), nameof(Workforce.RegisterWorkerHandler.Handle)), Verifies(typeof(GrantAccessHandler), nameof(GrantAccessHandler.Handle))]
    public async Task InternalCommandMeetsTheSamePolicy()
    {
        using var founder = app.NewBrowser();
        var orgPath = await founder.Provision(await founder.Page("/"), new Dictionary<string, string> { ["name"] = "Internal Ltd", ["founder"] = "Ivy" });
        var page = await founder.Page(orgPath + "/members");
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

    [Fact, Verifies(typeof(GrantAccessHandler), nameof(GrantAccessHandler.Handle)), Verifies(typeof(Delegation), nameof(Delegation.CoverUntil))]
    public async Task GrantFormDatesAndScheduledAuthorityMeetTheRules()
    {
        var cancel = TestContext.Current.CancellationToken;
        using var founder = app.NewBrowser();
        var orgPath = await founder.Provision(await founder.Page("/"), new Dictionary<string, string> { ["name"] = "Dates Ltd", ["founder"] = "Dot" });
        var page = await founder.Page(orgPath);
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string> { ["name"] = "North" }));
        await Ok(founder.Submit(page, "Add a unit", new Dictionary<string, string> { ["name"] = "South" }));
        page = await founder.Page(orgPath + "/members");
        await Ok(AddMember(founder, page, "Fay"));
        await Ok(AddMember(founder, page, "Ray"));
        page = await founder.Page(orgPath + "/members");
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

    [Fact, Verifies(typeof(ReadMemberDirectory), nameof(ReadMemberDirectory.Fetch))]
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
            var events = new List<object> { new MembershipStarted(id, Shared.IdentityId.New(), name, admin, past), new MembershipLinked(id, past) };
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
        // A member whose join is unfinished has no link event, and stays out of the directory.
        await using (var session = store.LightweightSession(tenant))
        {
            var unlinked = Shared.MembershipId.New();
            session.Events.StartStream<MemberAccess>(unlinked.Value, new MembershipStarted(unlinked, Shared.IdentityId.New(), "Unlinked", admin, past));
            await session.SaveChangesAsync(cancel);
        }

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

    /// <summary>Provisions a shared root through its saga, as the HTTP endpoint does, and waits until it is active.</summary>
    private async Task<Onboarding.ProvisionOrganisation> Provision(string name, string founder)
    {
        var request = Onboarding.ProvisioningRequest.Create(Guid.NewGuid(), "identity:test", Shared.IdentityId.New(), name, founder,
            Tenancy.StorageChoice.Shared);
        using (var scope = app.Services.CreateScope())
            await scope.ServiceProvider.GetRequiredService<Wolverine.IMessageBus>().InvokeAsync(new Onboarding.StartProvisioning(request),
                TestContext.Current.CancellationToken);
        await Provisioned(app.Services, request.Id);
        return request.Command();
    }

    /// <summary>Waits until a provisioning request completes.</summary>
    internal static async Task Provisioned(IServiceProvider services, Guid request)
    {
        var control = services.GetRequiredService<Tenancy.IControlPlaneStore>();
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            await using (var session = control.QuerySession())
            {
                var record = await session.LoadAsync<Onboarding.ProvisioningRequest>(request, TestContext.Current.CancellationToken);
                if (record?.Status == Onboarding.ProvisioningStatus.Completed) return;
                Assert.NotEqual(Onboarding.ProvisioningStatus.Failed, record?.Status);
            }
            Assert.True(DateTime.UtcNow < deadline, "Provisioning didn't complete within 30 seconds.");
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }
    }

    private async Task<int> MemberCount(string orgPath)
    {
        await using var session = app.Services.GetRequiredService<IDocumentStore>().QuerySession(orgPath["/orgs/".Length..]);
        return (await session.Query<MemberAccess>().ToListAsync(TestContext.Current.CancellationToken)).Count;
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

    /// <summary>
    /// Checks that the organisation has one active placement, one chart event, one linked founding member with one
    /// grant, and one confirmed identity link.
    /// </summary>
    internal static async Task AssertProvisionedOnce(IServiceProvider services, string orgPath)
    {
        var cancel = TestContext.Current.CancellationToken;
        var tenant = orgPath["/orgs/".Length..];
        var organisation = Guid.ParseExact(tenant, "N");
        await using var session = services.GetRequiredService<IDocumentStore>().QuerySession(tenant);
        var founder = Assert.Single(await session.Query<MemberAccess>().ToListAsync(cancel));
        Assert.Single(founder.Grants);
        Assert.True(founder.Linked);
        Assert.Single(await session.Events.FetchStreamAsync(organisation, token: cancel));
        await using var global = services.GetRequiredService<Tenancy.IControlPlaneStore>().QuerySession();
        var link = Assert.Single(await global.Query<Identity.IdentityMembership>()
            .Where(link => link.OrganisationKey == organisation).ToListAsync(cancel));
        Assert.True(link.Confirmed);
        Assert.True((await global.LoadAsync<Tenancy.OrganisationPlacement>(organisation, cancel))!.IsActive);
        Assert.Single(await global.Query<Tenancy.OrganisationPlacement>().ToListAsync(cancel), p => p.Id == organisation);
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
