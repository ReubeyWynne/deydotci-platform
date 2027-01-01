using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using Deydotci.Identity.Accounts;
using Deydotci.Identity.SignIn;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Testcontainers.PostgreSql;
using Wolverine;
using Xunit;

namespace Deydotci.Platform.Api;

/// <summary>
/// The hosts without the development sign-in, against PostgreSQL and a Keycloak server with two realms. The realms are
/// the ones that local development uses.
/// </summary>
public class SignInFixture : PlatformHost, IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    protected override string Connection => postgres.GetConnectionString();

    private readonly IContainer keycloak = new ContainerBuilder("keycloak/keycloak:26.8.4")
        .WithCommand("start-dev", "--import-realm")
        .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin").WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", "admin")
        .WithResourceMapping(DirectoryPath.Of(Path.Combine(RepositoryRoot(), "dev", "keycloak")), DirectoryPath.Of("/opt/keycloak/data/import"))
        .WithPortBinding(8080, assignRandomHostPort: true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request =>
            request.ForPort(8080).ForPath("/realms/meridian/.well-known/openid-configuration")))
        .Build();

    private readonly HttpClient admin = new();

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private string Provider => $"http://localhost:{keycloak.GetMappedPublicPort(8080)}";

    public virtual async ValueTask InitializeAsync() => await Task.WhenAll(postgres.StartAsync(Cancel), keycloak.StartAsync(Cancel));

    protected override void ConfigureIdentity(IWebHostBuilder builder)
    {
        builder.UseSetting("Auth:DevelopmentSignIn", "false");
        foreach (var realm in new[] { "harbour", "meridian" })
            builder.UseSetting($"Auth:Providers:{realm}:Authority", $"{Provider}/realms/{realm}");
    }

    /// <summary>Adds an account to a realm. Its username starts with the realm's name and is also its password.</summary>
    public async Task<string> NewAccount(string realm, string name, string? email = null)
    {
        // Keycloak's admin tokens last a minute, so each call asks for one.
        using var signIn = await admin.PostAsync($"{Provider}/realms/master/protocol/openid-connect/token", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["grant_type"] = "password", ["client_id"] = "admin-cli", ["username"] = "admin", ["password"] = "admin" }), Cancel);
        var token = (await signIn.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("access_token").GetString();
        var username = $"{realm}-{name.ToLowerInvariant()}-{Guid.NewGuid():N}"[..32];
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{Provider}/admin/realms/{realm}/users")
        {
            Headers = { Authorization = new AuthenticationHeaderValue("Bearer", token) },
            Content = JsonContent.Create(new
            {
                username, enabled = true, emailVerified = true, email = email ?? $"{username}@example.com", firstName = name, lastName = "Test",
                credentials = new[] { new { type = "password", value = username, temporary = false } },
            }),
        };
        using var created = await admin.SendAsync(request, Cancel);
        created.EnsureSuccessStatusCode();
        return username;
    }

    /// <summary>
    /// Makes every sign-in of a person's session older, as if they had left the browser open. It rewrites the identity
    /// host's own cookie with that host's keys. The pages then get a token from that session.
    /// </summary>
    public async Task Age(Person person, TimeSpan age)
    {
        const string scheme = CookieAuthenticationDefaults.AuthenticationScheme, cookie = "deydotci.identity";
        var format = Identity.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(scheme).TicketDataFormat;
        var ticket = format.Unprotect(person.Site.Cookie(cookie, IdentityAddress))!;
        var aged = ticket.Principal.Claims.Select(claim => claim.Type != Session.SignInsClaim ? claim
            : new Claim(claim.Type, (CompletedSignIn.Parse(claim.Value) is var sign ? sign with { At = sign.At - age } : default).ToString()));
        person.Site.SetCookie(cookie, format.Protect(new(new ClaimsPrincipal(new ClaimsIdentity(aged, scheme)), ticket.Properties, scheme)), IdentityAddress);
        using var back = await person.Follow("/sign-in");
        Assert.Equal((HttpStatusCode.Found, "/"), (back.StatusCode, back.Headers.Location?.OriginalString));
    }

    public Person NewPerson() => new(NewBrowser());

    internal static string RepositoryRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "Deydotci.slnx"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("The tests must run inside the repository.");
    }

    public override async ValueTask DisposeAsync()
    {
        try { await base.DisposeAsync(); }
        finally
        {
            admin.Dispose();
            await Task.WhenAll(postgres.DisposeAsync().AsTask(), keycloak.DisposeAsync().AsTask());
        }
    }
}

/// <summary>
/// Keeps a provider's cookies as a browser does. Browsers send Secure cookies to localhost over HTTP, but
/// <see cref="CookieContainer"/> doesn't. It also answers Keycloak's Version attribute with a header that Keycloak can't
/// read. This removes both attributes first.
/// </summary>
public sealed class LocalhostCookies() : DelegatingHandler(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
{
    private readonly CookieContainer cookies = new();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        if (cookies.GetCookieHeader(request.RequestUri!) is { Length: > 0 } header) request.Headers.Add("Cookie", header);
        var response = await base.SendAsync(request, cancellation);
        if (response.Headers.TryGetValues("Set-Cookie", out var set))
            foreach (var cookie in set)
                cookies.SetCookies(request.RequestUri!, cookie.Replace(";Secure", "").Replace(";Version=1", ""));
        return response;
    }
}

/// <summary>One person at one computer: a browser at the hosts, and the same browser's cookies at the providers.</summary>
public sealed class Person(Browser site) : IDisposable
{
    private readonly HttpClient providers = new(new LocalhostCookies());

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public Browser Site => site;

    /// <summary>
    /// Follows a sign-in link through the hosts and the provider, and returns where it ends: the redirect of the pages for
    /// a known account, or a page of the identity host. Each provider gets the account from its own realm.
    /// </summary>
    public async Task<HttpResponseMessage> Follow(string link, params string[] accounts) =>
        await site.Arrive(await site.Get(link), address => VisitAsync(address, accounts));

    private async Task<Uri> VisitAsync(Uri next, string[] accounts)
    {
        // The provider may move between pages of its own before it shows the login form or returns the browser.
        for (var step = 0; !next.IsDefaultPort; step++)
        {
            Assert.True(step < 5, $"The provider kept the browser at {next}.");
            var answer = await providers.GetAsync(next, Cancel);
            if (answer.StatusCode == HttpStatusCode.OK)
            {
                var page = await Browser.Read(answer);
                answer.Dispose();
                var account = accounts.Single(account => next.AbsolutePath.StartsWith($"/realms/{account.Split('-')[0]}/", StringComparison.Ordinal));
                var fields = new Dictionary<string, string> { ["username"] = account, ["password"] = account };
                answer = await providers.PostAsync(page.QuerySelector("form")!.GetAttribute("action"), new FormUrlEncodedContent(fields), Cancel);
            }
            using (answer)
            {
                Assert.True(answer.StatusCode == HttpStatusCode.Found, $"The provider answered {(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync(Cancel)}");
                next = answer.Headers.Location!;
            }
        }
        return next;
    }

    /// <summary>Signs in with an account that nobody has used, and creates an identity for it.</summary>
    public async Task Register(string provider, string account, string name, string returnTo = "/")
    {
        using var answer = await Follow($"/sign-in/{provider}?returnTo={Uri.EscapeDataString(returnTo)}", account);
        using var created = await Submit(answer, "Create your account", new() { ["name"] = name });
        Assert.Equal(returnTo, created.Headers.Location?.OriginalString);
    }

    public async Task Link(string provider, string account)
    {
        using var answer = await Follow($"/sign-in/{provider}?link=true", account);
        using var linked = await Submit(answer, "Link this sign-in");
        Assert.Equal("/", linked.Headers.Location?.OriginalString);
    }

    /// <summary>Submits a work email address on the identity host's page, and signs in at the provider that it leads to.</summary>
    public async Task<HttpResponseMessage> Find(HttpResponseMessage chooser, string email, string account) =>
        await site.Arrive(await site.Submit(await Browser.Read(chooser), "Find your sign-in", new Dictionary<string, string> { ["email"] = email },
            chooser.RequestMessage!.RequestUri), address => VisitAsync(address, [account]));

    /// <summary>Signs in with an account that an identity already holds.</summary>
    public async Task SignIn(string provider, string account, string returnTo = "/")
    {
        using var answer = await Follow($"/sign-in/{provider}?returnTo={Uri.EscapeDataString(returnTo)}", account);
        Assert.Equal((HttpStatusCode.Found, returnTo), (answer.StatusCode, answer.Headers.Location?.OriginalString));
    }

    public Task<string> Provision(string name) => site.Provision(name);

    /// <summary>Submits a form of a page and returns the status.</summary>
    public async Task<HttpStatusCode> Submit(string page, string form, Dictionary<string, string>? values = null)
    {
        using var response = await site.Submit(await site.Page(page), form, values);
        return response.StatusCode;
    }

    public async Task<HttpStatusCode> EndMembership(string organisation, string name)
    {
        var confirmation = await site.Confirm(await site.Page(organisation + "/members"), name, "End membership");
        using var response = await site.Submit(confirmation, $"End the membership of {name}");
        return response.StatusCode;
    }

    /// <summary>Submits a form of the page where a sign-in stopped, and follows the sign-in from there.</summary>
    public async Task<HttpResponseMessage> Submit(HttpResponseMessage page, string form, Dictionary<string, string>? values = null) =>
        await site.Arrive(await site.Submit(await Browser.Read(page), form, values, page.RequestMessage!.RequestUri));

    public Task<string> Invite(string organisation, string name) => site.Invite(organisation, name);

    public async Task<HttpResponseMessage> Accept(string invitation) => await site.Post(invitation + "/accept", new Dictionary<string, string>());

    public Task<string> Join(string invitation) => site.Join(invitation);

    public async Task<HttpStatusCode> Status(string path)
    {
        using var response = await site.Get(path);
        return response.StatusCode;
    }

    public void Dispose()
    {
        site.Dispose();
        providers.Dispose();
    }
}

/// <summary>The board examples for signing in, linking and switching, through real OpenID Connect redirects.</summary>
[Verifies(typeof(Caller), nameof(Caller.Of)), Verifies(typeof(SessionEndpoints))]
[Verifies(typeof(MemberLookup), nameof(MemberLookup.FindAsync))]
public class SignInTests(SignInFixture app) : IClassFixture<SignInFixture>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static readonly Dictionary<string, string> OnlyMeridian = new() { ["providers"] = "meridian" };

    private async Task<int> Bindings(string provider, string name)
    {
        using var scope = app.Identity.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<IdentityDatabase>();
        var accounts = database.Accounts.Where(account => account.DisplayName == name).Select(account => account.Id).ToArray();
        return database.Bindings.Count(binding => binding.Provider == provider && accounts.Contains(binding.AccountId));
    }

    private async Task<MemberAccess[]> Members(string organisation)
    {
        await using var session = app.Services.GetRequiredService<IDocumentStore>().QuerySession(organisation["/orgs/".Length..]);
        return [.. await session.Query<MemberAccess>().ToListAsync(Cancel)];
    }

    [Fact]
    public async Task AnUnknownAccountCreatesNothingUntilThePersonConfirmsAndEqualEmailsNeverLink()
    {
        var email = $"ada-{Guid.NewGuid():N}@example.com";
        var harbour = await app.NewAccount("harbour", "Ada", email);
        var meridian = await app.NewAccount("meridian", "Ada", email);

        using var ada = app.NewPerson();
        using (var first = await ada.Follow("/sign-in/harbour", harbour))
        {
            Assert.Equal(HttpStatusCode.OK, first.StatusCode);
            // The identity host's pages have no script, and their policy refuses any.
            Assert.Contains("script-src 'none'", first.Headers.GetValues("Content-Security-Policy").Single());
            var page = await Browser.Read(first);
            Assert.Empty(page.Scripts);
            Assert.Contains("first time", page.Body!.TextContent);
        }
        Assert.Null((await ada.Site.Page("/")).QuerySelector(".dc-account-name"));
        var name = "Ada " + Guid.NewGuid().ToString("N");
        await ada.Register("harbour", harbour, name);
        Assert.Equal(name, (await ada.Site.Page("/")).QuerySelector(".dc-account-name")?.TextContent);
        Assert.Equal(1, await Bindings("harbour", name));

        // The same email address at another provider is another account that nobody has used.
        using var other = app.NewPerson();
        using var second = await other.Follow("/sign-in/meridian", meridian);
        Assert.Contains("first time", (await Browser.Read(second)).Body!.TextContent);
        Assert.Equal(0, await Bindings("meridian", name));
    }

    [Fact]
    public async Task ALinkedProviderOpensTheSameIdentityAndCannotMoveToAnother()
    {
        var (harbour, meridian) = (await app.NewAccount("harbour", "Ada"), await app.NewAccount("meridian", "Ada"));
        var name = "Ada " + Guid.NewGuid().ToString("N");
        using (var ada = app.NewPerson())
        {
            await ada.Register("harbour", harbour, name);
            await ada.Link("meridian", meridian);
            Assert.Contains("Linked: Harbour, Meridian", (await ada.Site.Page("/profile")).QuerySelector(".linked-providers")!.TextContent);
        }

        using var again = app.NewPerson();
        await again.SignIn("meridian", meridian);
        Assert.Equal(name, (await again.Site.Page("/")).QuerySelector(".dc-account-name")?.TextContent);

        // Ben proves that he controls Ada's Meridian account, but it already belongs to her identity.
        using var ben = app.NewPerson();
        var benName = "Ben " + Guid.NewGuid().ToString("N");
        await ben.Register("harbour", await app.NewAccount("harbour", "Ben"), benName);
        using var refused = await ben.Follow("/sign-in/meridian?link=true", meridian);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(benName, (await ben.Site.Page("/")).QuerySelector(".dc-account-name")?.TextContent);
        Assert.Equal((1, 0), (await Bindings("meridian", name), await Bindings("meridian", benName)));
    }

    [Fact, Verifies(typeof(Refusals), nameof(Refusals.AnswerAsync))]
    public async Task ALinkNeedsTheSessionThatStartedItAndTheAccountThatThePageShowed()
    {
        using var visitor = app.NewPerson();
        using (var closed = await visitor.Site.Get($"/orgs/{Guid.NewGuid():N}"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, closed.StatusCode);
            Assert.Contains("Sign in first", (await Browser.Read(closed)).Body!.TextContent);
        }
        foreach (var (link, expected) in new[]
        {
            ("/sign-in/harbour?link=true", HttpStatusCode.Unauthorized), ("/sign-in/unknown", HttpStatusCode.NotFound),
            (new Uri(PlatformHost.IdentityAddress, "/sign-in/complete").ToString(), HttpStatusCode.BadRequest),
        })
            using (var stopped = await visitor.Follow(link)) Assert.Equal((link, expected), (link, stopped.StatusCode));

        using var ada = app.NewPerson();
        await ada.Register("harbour", await app.NewAccount("harbour", "Ada"), "Ada");
        var meridian = await app.NewAccount("meridian", "Ada");
        using var page = await ada.Follow("/sign-in/meridian?link=true", meridian);
        using (var tampered = await ada.Submit(page, "Link this sign-in", new() { ["account"] = Guid.NewGuid().ToString("N") }))
            Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
        using (var changed = await ada.Submit(page, "Link this sign-in", new() { ["identity"] = Guid.NewGuid().ToString("N") }))
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        using (var late = await ada.Submit(page, "Link this sign-in")) Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);
        Assert.Equal("Linked: Harbour", (await ada.Site.Page("/profile")).QuerySelector(".linked-providers")!.TextContent);
    }

    [Fact]
    [Verifies(typeof(Onboarding.SetSignInPolicyHandler), nameof(Onboarding.SetSignInPolicyHandler.Handle)), Verifies(typeof(RefusedAccess), nameof(RefusedAccess.HandleAsync))]
    public async Task SwitchingOrganisationsMeetsTheDestinationsPolicy()
    {
        var (harbour, meridian) = (await app.NewAccount("harbour", "Ada"), await app.NewAccount("meridian", "Ada"));
        string acme, birch;
        using (var ada = app.NewPerson())
        {
            await ada.Register("harbour", harbour, "Ada");
            acme = await ada.Provision("Acme");
            birch = await ada.Provision("Birch");

            // Her own session has no Meridian sign-in yet, so this policy would lock her out.
            Assert.Equal(HttpStatusCode.BadRequest, await ada.Submit(acme, "Set the sign-in policy", OnlyMeridian));
            await ada.Link("meridian", meridian);
            Assert.Equal(HttpStatusCode.SeeOther, await ada.Submit(acme, "Set the sign-in policy", new(OnlyMeridian) { ["max-age"] = "60" }));
            Assert.Equal(HttpStatusCode.SeeOther, await ada.Submit(birch, "Set the sign-in policy", new() { ["providers"] = "harbour" }));
        }

        using var again = app.NewPerson();
        await again.SignIn("harbour", harbour);
        using (var refused = await again.Site.Get(acme))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            var links = (await Browser.Read(refused)).QuerySelectorAll("a[href^='/sign-in/']").Select(a => a.GetAttribute("href")).ToArray();
            Assert.Equal([$"/sign-in/meridian?returnTo={Uri.EscapeDataString(acme)}&fresh=true"], links);
        }
        // Every other entry point refuses too. A page request goes to the explanation.
        using (var export = await again.Site.Get(acme + "/workers.csv"))
            Assert.Equal((HttpStatusCode.Found, acme), (export.StatusCode, export.Headers.Location?.OriginalString));
        using (var write = await again.Site.Post(acme + "/units", new Dictionary<string, string> { ["name"] = "North" }))
            Assert.Equal(HttpStatusCode.Forbidden, write.StatusCode);
        Assert.Equal(HttpStatusCode.OK, await again.Status(birch));

        using (var met = await again.Follow($"/sign-in/meridian?returnTo={Uri.EscapeDataString(acme)}&fresh=true", meridian))
            Assert.Equal(acme, met.Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.OK, await again.Status(acme));
        // The session keeps the Harbour sign-in, so switching back needs no new one.
        Assert.Equal(HttpStatusCode.OK, await again.Status(birch));
    }

    /// <summary>The names of the providers that a page mentions anywhere, in text or in an address.</summary>
    private static string[] Mentioned(IHtmlDocument page) =>
        [.. new[] { "Harbour", "Meridian" }.Where(name => page.DocumentElement.OuterHtml.Contains(name, StringComparison.OrdinalIgnoreCase))];

    [Fact]
    [Verifies(typeof(FindSignIn), nameof(FindSignIn.Handle)), Verifies(typeof(ChooseSignIn), nameof(ChooseSignIn.Handle))]
    public async Task AVisitorFindsTheirProviderByWorkEmailAndNoPageListsProviders()
    {
        using var visitor = app.NewPerson();
        Assert.Empty(Mentioned(await visitor.Site.Page("/")));
        using var chooser = await visitor.Follow("/sign-in");
        Assert.Empty(Mentioned(await Browser.Read(chooser)));
        foreach (var unknown in new[] { "ada@elsewhere.example", "ada", "ada@sub.harbour.example" })
            using (var lost = await visitor.Submit(chooser, "Find your sign-in", new() { ["email"] = unknown }))
            {
                Assert.Equal((unknown, HttpStatusCode.BadRequest), (unknown, lost.StatusCode));
                Assert.Contains("can't find a sign-in", (await Browser.Read(lost)).Body!.TextContent);
            }

        var account = await app.NewAccount("harbour", "Ada");
        using var found = await visitor.Find(chooser, "Ada@Harbour.example", account);
        Assert.Contains("this Harbour account", (await Browser.Read(found)).Body!.TextContent);
    }

    [Fact]
    [Verifies(typeof(Onboarding.ProvisionOrganisationHandler), nameof(Onboarding.ProvisionOrganisationHandler.Handle)), Verifies(typeof(OrganisationEndpoints), nameof(OrganisationEndpoints.Get))]
    [Verifies(typeof(JoiningEndpoints), nameof(JoiningEndpoints.Open)), Verifies(typeof(Onboarding.SetSignInPolicyHandler), nameof(Onboarding.SetSignInPolicyHandler.Handle))]
    public async Task ACustomerNeverSeesTheProviderOfAnother()
    {
        using var mia = app.NewPerson();
        await mia.Register("meridian", await app.NewAccount("meridian", "Mia"), "Mia");
        var birch = await mia.Provision("Birch");
        var page = await mia.Site.Page(birch);
        Assert.Equal(["Meridian"], Mentioned(page));
        Assert.Equal(["Only Meridian"], page.QuerySelectorAll("select[name='providers'] option").Select(option => option.TextContent.Trim()));
        Assert.Empty(Mentioned(await mia.Site.Page("/")));
        Assert.Equal(["Meridian"], Mentioned(await mia.Site.Page("/profile")));

        // The answer is the same for another customer's provider and for one that doesn't exist.
        var answers = new List<string>();
        foreach (var hidden in new[] { "harbour", "unknown" })
            using (var refused = await mia.Site.Submit(await mia.Site.Page(birch), "Set the sign-in policy", new Dictionary<string, string> { ["providers"] = hidden }))
            {
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
                answers.Add((await Browser.Read(refused)).Body!.TextContent);
            }
        Assert.Equal(answers[0], answers[1]);
        Assert.Equal(HttpStatusCode.BadRequest, await mia.Submit(birch, "Set the sign-in policy", new() { ["providers"] = "" }));

        // An invitation offers the organisation's own provider. A member with another account links that provider on arrival.
        var invitation = await mia.Invite(birch, "Ben");
        using var ben = app.NewPerson();
        Assert.Equal(["Meridian"], Mentioned(await ben.Site.Page(invitation)));
        await ben.Register("harbour", await app.NewAccount("harbour", "Ben"), "Ben", invitation);
        using (var accepted = await ben.Accept(invitation)) Assert.Equal(HttpStatusCode.Found, accepted.StatusCode);
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await ben.Status(birch) == HttpStatusCode.NotFound && DateTime.UtcNow < deadline) await Task.Delay(100, Cancel);
        using (var refused = await ben.Site.Get(birch))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            var link = Assert.Single((await Browser.Read(refused)).QuerySelectorAll("a[href^='/sign-in/']"));
            Assert.Equal("Link Meridian", link.TextContent);
            using var asked = await ben.Follow(link.GetAttribute("href")!, await app.NewAccount("meridian", "Ben"));
            using var linked = await ben.Submit(asked, "Link this sign-in");
            Assert.Equal(birch, linked.Headers.Location?.OriginalString);
        }
        Assert.Equal(HttpStatusCode.OK, await ben.Status(birch));
    }

    [Fact]
    [Verifies(typeof(IssueInvitationHandler), nameof(IssueInvitationHandler.Handle)), Verifies(typeof(ClaimInvitationHandler), nameof(ClaimInvitationHandler.Handle)), Verifies(typeof(ReserveMembershipHandler), nameof(ReserveMembershipHandler.Handle))]
    [Verifies(typeof(Onboarding.RevokeMembershipHandler), nameof(Onboarding.RevokeMembershipHandler.Handle)), Verifies(typeof(EndIdentityMembershipHandler), nameof(EndIdentityMembershipHandler.Handle))]
    [Verifies(typeof(JoiningEndpoints)), Verifies(typeof(AccessEndpoints), nameof(AccessEndpoints.Invite)), Verifies(typeof(AccessEndpoints), nameof(AccessEndpoints.EndMembership))]
    public async Task OneRevokedMembershipLeavesTheOtherUsableAndThePersonCanJoinAgain()
    {
        using var ada = app.NewPerson();
        await ada.Register("harbour", await app.NewAccount("harbour", "Ada"), "Ada");
        var acme = await ada.Provision("Acme");
        var birch = await ada.Provision("Birch");
        var invitation = await ada.Invite(acme, "Ben");

        // Ben signs in from the invitation, so he returns to it.
        using var ben = app.NewPerson();
        await ben.Register("harbour", await app.NewAccount("harbour", "Ben"), "Ben", invitation);
        Assert.Contains("You are invited as Ben.", (await ben.Site.Page(invitation)).Body!.TextContent);
        Assert.Equal(acme, await ben.Join(invitation));
        Assert.Equal(acme, await ben.Join(invitation));
        Assert.Equal(2, (await Members(acme)).Length);

        using var mallory = app.NewPerson();
        await mallory.Register("meridian", await app.NewAccount("meridian", "Mallory"), "Mallory");
        using (var stolen = await mallory.Accept(invitation)) Assert.Equal(HttpStatusCode.NotFound, stolen.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, await mallory.Status(invitation));
        Assert.Equal(HttpStatusCode.NotFound, await mallory.Status(acme));

        Assert.Equal(birch, await ben.Join(await ada.Invite(birch, "Ben")));
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (await ben.Status(acme), await ben.Status(birch)));

        Assert.Equal(HttpStatusCode.SeeOther, await ada.EndMembership(acme, "Ben"));
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.OK), (await ben.Status(acme), await ben.Status(birch)));
        Assert.DoesNotContain("Ben", (await ada.Site.Page(acme + "/members")).Body!.TextContent);

        await NoLongerListed(ben, acme);
        Assert.NotNull((await ben.Site.Page("/")).QuerySelector($"a[href='{birch}']"));

        // He joins again through a new invitation, and is revoked again.
        var second = await ada.Invite(acme, "Ben");
        Assert.Equal(acme, await ben.Join(second));
        Assert.Equal(HttpStatusCode.OK, await ben.Status(acme));
        Assert.Equal(HttpStatusCode.SeeOther, await ada.EndMembership(acme, "Ben"));
        await NoLongerListed(ben, acme);

        // Neither used invitation works again, and trying them doesn't block a third.
        foreach (var used in new[] { invitation, second })
            using (var replayed = await ben.Accept(used)) Assert.Equal(HttpStatusCode.BadRequest, replayed.StatusCode);
        Assert.Equal(acme, await ben.Join(await ada.Invite(acme, "Ben")));
        Assert.Equal(HttpStatusCode.OK, await ben.Status(acme));
    }

    /// <summary>Waits until the control plane has followed a revocation, through its durable message.</summary>
    private static async Task NoLongerListed(Person person, string organisation)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while ((await person.Site.Page("/")).QuerySelector($"a[href='{organisation}']") is not null)
        {
            Assert.True(DateTime.UtcNow < deadline, "The home page still lists the organisation.");
            await Task.Delay(100, Cancel);
        }
    }

    [Fact]
    [Verifies(typeof(MemberAuthorization), nameof(MemberAuthorization.HandleAsync)), Verifies(typeof(Onboarding.SetSignInPolicyHandler), nameof(Onboarding.SetSignInPolicyHandler.Handle)), Verifies(typeof(Onboarding.RevokeMembershipHandler), nameof(Onboarding.RevokeMembershipHandler.Handle))]
    public async Task AnAdministratorOfOneUnitCannotChangeTheOrganisationAndTheirInvitationsEndWithThem()
    {
        using var ada = app.NewPerson();
        await ada.Register("harbour", await app.NewAccount("harbour", "Ada"), "Ada");
        var acme = await ada.Provision("Acme");
        Assert.Equal(HttpStatusCode.SeeOther, await ada.Submit(acme, "Add a unit", new() { ["name"] = "North" }));
        using var nadia = app.NewPerson();
        await nadia.Register("harbour", await app.NewAccount("harbour", "Nadia"), "Nadia");
        await nadia.Join(await ada.Invite(acme, "Nadia"));
        var form = await ada.Site.Page(acme + "/members");
        string Option(string select, string text) => form.QuerySelectorAll($"select[name='{select}'] option").First(o => o.TextContent.Contains(text)).GetAttribute("value")!;
        Assert.Equal(HttpStatusCode.SeeOther, await ada.Submit(acme + "/members", "Grant access", new()
        {
            ["member"] = Option("member", "Nadia"), ["role"] = "administrator", ["unit"] = Option("unit", "North"), ["scope"] = "subtree",
        }));

        var members = await Members(acme);
        var (founder, delegated) = (members.Single(m => m.DisplayName == "Ada"), members.Single(m => m.DisplayName == "Nadia"));
        using (var policy = await nadia.Site.Post(acme + "/sign-in-policy", new Dictionary<string, string> { ["providers"] = "harbour" }))
            Assert.Equal(HttpStatusCode.Forbidden, policy.StatusCode);
        using (var revoke = await nadia.Site.Post(acme + "/members/revoke", new Dictionary<string, string> { ["member"] = founder.Id.ToString() }))
            Assert.Equal(HttpStatusCode.Forbidden, revoke.StatusCode);
        var tenant = acme["/orgs/".Length..];
        var organisation = new RootOrganisationId(Guid.ParseExact(tenant, "N"));
        using (var scope = app.Services.CreateScope())
        {
            var bus = scope.ServiceProvider.GetRequiredService<IMessageBus>();
            await Assert.ThrowsAsync<AccessDeniedException>(() => bus.InvokeForTenantAsync(tenant,
                new Onboarding.SetSignInPolicy(organisation, delegated.Id, ["harbour"], null, [new("harbour", DateTimeOffset.UtcNow)], ["harbour"]), Cancel));
            await Assert.ThrowsAsync<AccessDeniedException>(() => bus.InvokeForTenantAsync(tenant,
                new RevokeMembership(organisation, delegated.Id, founder.Id), Cancel));
        }

        // Nadia may invite while she administers North. Once her membership ends, her open invitation joins nobody.
        var invitation = await nadia.Invite(acme, "Olga");
        Assert.Equal(HttpStatusCode.SeeOther, await ada.EndMembership(acme, "Nadia"));
        using var olga = app.NewPerson();
        await olga.Register("harbour", await app.NewAccount("harbour", "Olga"), "Olga");
        string progress;
        using (var accepted = await olga.Accept(invitation)) progress = accepted.Headers.Location!.OriginalString;
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await olga.Status(progress) == HttpStatusCode.OK && DateTime.UtcNow < deadline) await Task.Delay(100, Cancel);
        using (var rejected = await olga.Site.Get(progress))
        {
            Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
            Assert.Contains("can't add members any more", (await Browser.Read(rejected)).Body!.TextContent);
        }
        // Only the person who is joining sees the progress page.
        Assert.Equal(HttpStatusCode.NotFound, await ada.Status(progress));
        Assert.Equal(2, (await Members(acme)).Length);
        Assert.Equal(acme, await olga.Join(await ada.Invite(acme, "Olga")));
    }
}
