using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Protection;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using Deydotci.Platform.Workforce;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Xunit;

namespace Deydotci.Platform.Api;

/// <summary>The sign-in hosts with every log line kept, at the most detailed level.</summary>
public sealed class DisclosureFixture : SignInFixture
{
    public OpenBaoServer Keys { get; } = new();

    public override async ValueTask InitializeAsync() => await Task.WhenAll(base.InitializeAsync().AsTask(), Keys.StartAsync());

    public override async ValueTask DisposeAsync()
    {
        try { await base.DisposeAsync(); }
        finally { await Keys.DisposeAsync(); }
    }

    public ConcurrentQueue<string> Log { get; } = [];

    protected override void ConfigureEveryHost(IWebHostBuilder builder)
    {
        base.ConfigureEveryHost(builder);
        builder.ConfigureLogging(logging => logging.ClearProviders().AddFilter(null, LogLevel.Trace).AddProvider(new Collector(Log)));
        builder.UseSetting("Logging:LogLevel:Default", "Trace").UseSetting("Keys:Address", Keys.Address);
    }

    private sealed class Collector(ConcurrentQueue<string> log) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string category) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format) =>
            log.Enqueue($"{level}: {format(state, ex)} {ex}");
        public void Dispose() { }
    }
}

/// <summary>The board examples for confidential details, through the pages, PostgreSQL and real sign-ins.</summary>
[Verifies(typeof(WorkforceEndpoints))]
public class WorkerDisclosureTests(DisclosureFixture app) : IClassFixture<DisclosureFixture>
{
    private const string Reveal = "Reveal a confidential detail";

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static Dictionary<string, string> Attempt => new() { ["category"] = "BankAccount", ["purpose"] = "Payroll" };

    private static async Task<(HttpStatusCode Status, string Html)> Read(Task<HttpResponseMessage> request)
    {
        using var response = await request;
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Cancel));
    }

    private async Task<(Person Person, string Account)> Join(Person inviter, string organisation, string name, string role, string unit)
    {
        var person = app.NewPerson();
        var account = await app.NewAccount("harbour", name);
        await person.Register("harbour", account, name);
        await person.Join(await inviter.Invite(organisation, name));
        var page = await inviter.Site.Page(organisation + "/members");
        string Option(string select, string text) => page.QuerySelectorAll($"form[aria-label='Grant access'] select[name='{select}'] option")
            .Single(o => o.TextContent.Trim().TrimStart('·', ' ') == text).GetAttribute("value")!;
        Assert.Equal(HttpStatusCode.SeeOther, await inviter.Submit(organisation + "/members", "Grant access", new()
        {
            ["member"] = Option("member", name), ["role"] = role, ["unit"] = Option("unit", unit), ["scope"] = "subtree",
        }));
        return (person, account);
    }

    [Fact]
    [Verifies(typeof(DiscloseWorkerDetailHandler), nameof(DiscloseWorkerDetailHandler.Handle)), Verifies(typeof(RecordWorkerDetailHandler), nameof(RecordWorkerDetailHandler.Handle))]
    [Verifies(typeof(ListDisclosuresHandler), nameof(ListDisclosuresHandler.Handle)), Verifies(typeof(GetWorkerHandler), nameof(GetWorkerHandler.Handle))]
    public async Task ADisclosureNeedsPermissionAndARecentSignInAndTheAuditHoldsNoValue()
    {
        var secret = "ACCT" + Guid.NewGuid().ToString("N");
        using var ada = app.NewPerson();
        await ada.Register("harbour", await app.NewAccount("harbour", "Ada"), "Ada");
        var acme = await ada.Provision("Acme");
        foreach (var unit in new[] { "North", "South" })
            Assert.Equal(HttpStatusCode.SeeOther, await ada.Submit(acme, "Add a unit", new() { ["name"] = unit }));
        Assert.Equal(HttpStatusCode.SeeOther, await ada.Submit(acme, "Add an employer", new()));
        var page = await ada.Site.Page(acme + "/workers");
        foreach (var (name, unit) in new[] { ("Nell", "North"), ("Sam", "South") })
            Assert.Equal(HttpStatusCode.SeeOther, await ada.Submit(acme + "/workers", "Register a worker", new()
            {
                ["name"] = name, ["first-day"] = "2026-01-05",
                ["unit"] = page.QuerySelectorAll("form[aria-label='Register a worker'] option").Single(o => o.TextContent.Contains(unit)).GetAttribute("value")!,
            }));
        page = await ada.Site.Page(acme + "/workers");
        string Worker(string name) => page.QuerySelectorAll("table a").Single(a => a.TextContent.Trim() == name).GetAttribute("href")!;
        var (nell, sam) = (Worker("Nell"), Worker("Sam"));
        foreach (var worker in new[] { nell, sam })
            Assert.Equal(HttpStatusCode.SeeOther, await ada.Submit(worker, "Record a confidential detail", new() { ["category"] = "BankAccount", ["value"] = secret }));
        Assert.Equal(HttpStatusCode.SeeOther, await ada.Submit(nell, "Record a confidential detail", new() { ["category"] = "HomeAddress", ["value"] = "1 High Street" }));

        // The worker page and the export mask or omit the value, even for the administrator.
        var masked = (await ada.Site.Page(nell)).Body!;
        Assert.Contains(Sensitive.Mask, masked.TextContent);
        Assert.DoesNotContain(secret, masked.InnerHtml);

        // A request can carry every signal of its page, so the field for a new value has none.
        Assert.DoesNotContain(masked.QuerySelector("form[aria-label='Record a confidential detail'] input[name='value']")!.Attributes,
            attribute => attribute.Name.StartsWith("data-", StringComparison.Ordinal) && attribute.Name != "data-hw");
        Assert.DoesNotContain(secret, (await Read(ada.Site.Get(acme + "/workers.csv"))).Html);

        var (ben, benAccount) = await Join(ada, acme, "Ben", "confidential-reader", "North");
        var (rob, _) = await Join(ada, acme, "Rob", "workforce-reader", "North");
        using var benBrowser = ben;
        using var robBrowser = rob;

        // Ben has just signed in, so he can reveal the value.
        using (var revealed = await ben.Site.Submit(await ben.Site.Page(nell), Reveal, Attempt))
        {
            Assert.Equal((HttpStatusCode.OK, true), (revealed.StatusCode, revealed.Headers.CacheControl?.NoStore == true));
            Assert.Equal(secret, (await Browser.Read(revealed)).QuerySelector(".disclosed")!.TextContent);
        }

        // Eleven minutes later the page offers a sign-in instead, and the action itself refuses too.
        await app.Age(ben, TimeSpan.FromMinutes(11));
        page = await ben.Site.Page(nell);
        Assert.DoesNotContain(page.QuerySelectorAll("form"), form => form.GetAttribute("aria-label") == Reveal);
        var again = page.QuerySelector(".step-up a")!.GetAttribute("href")!;
        var late = await Read(ben.Site.Post(nell + "/disclosures", Attempt));
        Assert.Equal(HttpStatusCode.Forbidden, late.Status);
        Assert.Contains("Sign in again to continue", late.Html);
        Assert.DoesNotContain(secret, late.Html);

        // Rob can read Nell and not her details. Ben can't learn that Sam exists.
        Assert.DoesNotContain((await rob.Site.Page(nell)).QuerySelectorAll("form"), form => form.GetAttribute("aria-label") == Reveal);
        Assert.Equal(HttpStatusCode.Forbidden, (await Read(rob.Site.Post(nell + "/disclosures", Attempt))).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Read(ben.Site.Post(sam + "/disclosures", Attempt))).Status);
        foreach (var bad in new[] { new Dictionary<string, string>(Attempt) { ["purpose"] = secret }, new(Attempt) { ["category"] = "1" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await Read(rob.Site.Post(nell + "/disclosures", bad))).Status);

        // A message from inside the host meets the same policy, and a disclosure whose record can't commit returns no value.
        var tenant = acme["/orgs/".Length..];
        var store = app.Services.GetRequiredService<IDocumentStore>();
        await using var session = store.QuerySession(tenant);
        var members = await session.Query<MemberAccess>().ToListAsync(Cancel);
        MembershipId Id(string name) => members.Single(m => m.DisplayName == name).Membership;
        var nellId = new WorkerId(Guid.ParseExact(nell[^32..], "N"));
        using (var scope = app.Services.CreateScope())
        {
            var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            var command = new DiscloseWorkerDetail(new(Guid.ParseExact(tenant, "N")), Id("Ben"), nellId, DisclosureId.New(),
                DetailCategory.BankAccount, DisclosurePurpose.Payroll, []);
            var refused = await bus.InvokeForTenantAsync<Disclosure>(tenant, command, Cancel);
            Assert.Equal((DisclosureOutcome.StepUpRequired, null), (refused.Outcome, refused.Value));
            var unrecordable = await Assert.ThrowsAnyAsync<Exception>(() => bus.InvokeForTenantAsync<Disclosure>(tenant,
                command with { Session = [new("harbour", DateTimeOffset.UtcNow)] }, Cancel));
            Assert.True(Collision.Is(unrecordable), unrecordable.ToString());

            await Assert.ThrowsAsync<InvalidCommandException>(() => bus.InvokeForTenantAsync(tenant, new RecordWorkerDetail(command.Organisation,
                Id("Ada"), nellId, DetailCategory.BankAccount, new Sensitive(secret + "\0x")), Cancel));
        }

        // The page's own link leads to a fresh sign-in at the provider, and back to the worker.
        using (var back = await ben.Follow(again, benAccount))
            Assert.Equal(nell, back.Headers.Location?.OriginalString);
        var restored = await Read(ben.Site.Submit(await ben.Site.Page(nell), Reveal, Attempt));
        Assert.Contains(secret, restored.Html);

        // The audit holds every attempt, newest first. Only its readers see it.
        page = await ada.Site.Page(acme + "/disclosures");
        Assert.Equal(["Ben|Nell|Revealed", "Ben|Nell|Refused: no recent sign-in", "Ben|Sam|Refused: no permission", "Rob|Nell|Refused: no permission",
                "Ben|Nell|Refused: no recent sign-in", "Ben|Nell|Revealed"],
            page.QuerySelectorAll("tbody tr").Select(row => string.Join("|", new[] { 1, 2, 5 }.Select(i => row.Children[i].TextContent.Trim()))));
        Assert.DoesNotContain(secret, page.DocumentElement.OuterHtml);
        Assert.Equal(HttpStatusCode.Forbidden, await ben.Status(acme + "/disclosures"));
        foreach (var (search, found) in new[] { ("q=rob", 1), ("q=SAM", 1), ("q=nell&result=Disclosed", 2), ("kind=HomeAddress", 0), ("kind=BankAccount&result=", 6) })
            Assert.Equal(found, (await ada.Site.Page($"{acme}/disclosures?{search}")).QuerySelectorAll("tbody tr").Length);
        Assert.Equal(HttpStatusCode.BadRequest, await ada.Status(acme + "/disclosures?result=1"));

        // The database holds the value only in encrypted form, and no log line holds it at all.
        Assert.Contains(app.Log, line => line.Contains("mt_doc_confidentialdetails", StringComparison.Ordinal));
        Assert.DoesNotContain(app.Log, line => line.Contains(secret, StringComparison.Ordinal));
        Assert.Equal(["shared: public.mt_doc_confidentialdetails"], await TablesHolding("vault:v1:"));
        Assert.Empty(await TablesHolding(secret));

        // While OpenBao is down, details are unavailable and the rest of the platform works. Afterwards the same host
        // carries on, with nothing to restart.
        await app.Keys.StopAsync();
        Assert.Equal(HttpStatusCode.OK, await ben.Status(nell));
        var down = await Read(ben.Site.Post(nell + "/disclosures", Attempt));
        Assert.Equal((HttpStatusCode.ServiceUnavailable, false), (down.Status, down.Html.Contains(secret)));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, await ada.Submit(nell, "Record a confidential detail", new() { ["category"] = "NationalId", ["value"] = secret }));
        await app.Keys.StartAsync();
        Assert.Contains(secret, (await Read(ben.Site.Post(nell + "/disclosures", Attempt))).Html);

        // A value copied to another worker, even with its own key, can't be read there.
        await using (var tampered = store.LightweightSession(tenant))
        {
            var samId = Guid.ParseExact(sam[^32..], "N");
            var (from, to) = ((await tampered.LoadAsync<ConfidentialDetails>(nellId.Value, Cancel))!, (await tampered.LoadAsync<ConfidentialDetails>(samId, Cancel))!);
            tampered.Store(to.With(DetailCategory.BankAccount, from.Values[DetailCategory.BankAccount]));
            await tampered.SaveChangesAsync(Cancel);
        }
        var moved = await Read(ada.Site.Post(sam + "/disclosures", Attempt));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, moved.Status);
        Assert.DoesNotContain(secret, moved.Html);
    }

    [Fact]
    public async Task AnOldSessionCannotLinkAnAccountThatWouldThenMeetStepUp()
    {
        var harbour = await app.NewAccount("harbour", "Ada");
        using var ada = app.NewPerson();
        await ada.Register("harbour", harbour, "Ada");
        await app.Age(ada, TimeSpan.FromMinutes(11));

        // Someone at Ada's unlocked browser tries both ways to link an account of their own.
        var mallory = await app.NewAccount("meridian", "Mallory");
        using var refused = await ada.Follow("/sign-in/meridian?link=true");
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        using (var offered = await ada.Follow("/sign-in/meridian", mallory))
        using (var linked = await ada.Submit(offered, "Link this sign-in"))
            Assert.Equal(HttpStatusCode.Forbidden, linked.StatusCode);
        Assert.Equal("Linked: Harbour", (await ada.Site.Page("/profile")).QuerySelector(".linked-providers")!.TextContent);

        // After a new sign-in through Harbour, the link carries on by itself and asks for confirmation.
        var again = (await Browser.Read(refused)).QuerySelector("a[href^='/sign-in/harbour']")!.GetAttribute("href")!;
        using var confirm = await ada.Follow(new Uri(PlatformHost.IdentityAddress, again).ToString(), harbour, mallory);
        Assert.Equal(HttpStatusCode.OK, confirm.StatusCode);
        Assert.Contains("Link Meridian to your account", (await Browser.Read(confirm)).Body!.TextContent);
    }

    /// <summary>
    /// The tables of the control plane and the shared database with a row that holds the text, in plain form or inside
    /// binary data. Wolverine stores messages and dead letters as binary data.
    /// </summary>
    private async Task<string[]> TablesHolding(string text)
    {
        var hex = Convert.ToHexString(System.Text.Encoding.UTF8.GetBytes(text)).ToLowerInvariant();
        var control = app.Services.GetRequiredService<TenantDatabaseOptions>();
        var found = new List<string>();
        foreach (var (label, connection) in new[]
        {
            ("control", control.ServerConnectionString),
            ("shared", new NpgsqlConnectionStringBuilder(control.ServerConnectionString) { Database = control.Prefix + Placement.SharedDatabase }.ConnectionString),
        })
        {
            await using var source = NpgsqlDataSource.Create(connection);
            var tables = new List<string>();
            await using (var list = source.CreateCommand("select format('%I.%I', n.nspname, c.relname) from pg_class c join pg_namespace n on n.oid = c.relnamespace where c.relkind in ('r', 'p') and not c.relispartition and n.nspname not in ('pg_catalog', 'information_schema')"))
            await using (var reader = await list.ExecuteReaderAsync(Cancel))
                while (await reader.ReadAsync(Cancel)) tables.Add(reader.GetString(0));
            foreach (var table in tables)
            {
                await using var count = source.CreateCommand($"select count(*) from {table} t where t::text like '%{text}%' or t::text like '%{hex}%'");
                if ((long)(await count.ExecuteScalarAsync(Cancel))! > 0) found.Add($"{label}: {table}");
            }
        }
        return [.. found.Order()];
    }
}
