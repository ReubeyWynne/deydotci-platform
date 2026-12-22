using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Deydotci.Platform.Access;
using Deydotci.Platform.Identity;
using Deydotci.Platform.Organisations;
using Deydotci.Platform.Shared;
using Deydotci.Platform.Tenancy;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;
using Wolverine;
using Xunit;

namespace Deydotci.Platform.Api;

/// <summary>
/// The host without the development sign-in, against PostgreSQL and a Keycloak server with two realms. The realms are
/// the ones that local development uses.
/// </summary>
public class SignInFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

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

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development")
            .UseSetting("ConnectionStrings:Platform", postgres.GetConnectionString())
            .UseSetting("Logging:LogLevel:Default", "Critical")
            .WithPagesOnTestServer();
        foreach (var realm in new[] { "harbour", "meridian" })
            builder.UseSetting($"Auth:Providers:{realm}:Authority", $"{Provider}/realms/{realm}");
    }

    /// <summary>Adds an account with its own username to a realm. The password is the username.</summary>
    public async Task<string> NewAccount(string realm, string name, string? email = null)
    {
        // Keycloak's admin tokens last a minute, so each call asks for one.
        using var signIn = await admin.PostAsync($"{Provider}/realms/master/protocol/openid-connect/token", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["grant_type"] = "password", ["client_id"] = "admin-cli", ["username"] = "admin", ["password"] = "admin" }), Cancel);
        var token = (await signIn.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("access_token").GetString();
        var username = $"{name.ToLowerInvariant()}-{Guid.NewGuid():N}"[..20];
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
    /// Makes every sign-in of a person's session older, as if they had left the browser open. It rewrites the platform's
    /// own cookie with the host's keys.
    /// </summary>
    public void Age(Person person, TimeSpan age)
    {
        const string scheme = Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationDefaults.AuthenticationScheme;
        var format = Services.GetRequiredService<Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.Cookies.CookieAuthenticationOptions>>()
            .Get(scheme).TicketDataFormat;
        var ticket = format.Unprotect(person.Site.Cookie("deydotci"))!;
        var identity = SessionCookie.IdentityOf(ticket.Principal)!.Value;
        var aged = SessionCookie.AuthenticationsOf(ticket.Principal).Aggregate(new System.Security.Claims.ClaimsPrincipal(),
            (principal, sign) => SessionCookie.Principal(principal, identity, sign with { At = sign.At - age }));
        person.Site.SetCookie("deydotci", format.Protect(new(aged, ticket.Properties, scheme)));
    }

    public Person NewPerson() => new(Browser.For(this));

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

/// <summary>One person at one computer: a browser on the platform, and the same browser's cookies at the providers.</summary>
public sealed class Person(Browser site) : IDisposable
{
    private readonly HttpClient providers = new(new LocalhostCookies());

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public Browser Site => site;

    /// <summary>
    /// Follows a sign-in link through the provider and back, and returns the platform's answer: a redirect for a known
    /// account, or the page that asks for confirmation.
    /// </summary>
    public async Task<HttpResponseMessage> Follow(string link, string account)
    {
        Uri next;
        using (var challenge = await site.Get(link))
        {
            Assert.True(challenge.StatusCode == HttpStatusCode.Found, $"{link} answered {(int)challenge.StatusCode}.");
            next = challenge.Headers.Location!;
        }
        // The page's own redirect leads to the host's challenge, which leads to the provider.
        Assert.StartsWith("/auth/", next.OriginalString);
        using (var challenge = await site.Get(next.OriginalString))
            next = challenge.Headers.Location!;
        Assert.True(next.IsAbsoluteUri, $"The challenge led to {next} and not to a provider.");
        // The provider may move between pages of its own before it shows the login form or returns to the platform.
        for (var step = 0; !next.AbsolutePath.StartsWith("/signin-oidc/", StringComparison.Ordinal); step++)
        {
            Assert.True(step < 5, $"The provider kept the browser at {next}.");
            var answer = await providers.GetAsync(next, Cancel);
            if (answer.StatusCode == HttpStatusCode.OK)
            {
                var page = await Read(answer);
                answer.Dispose();
                var fields = new Dictionary<string, string> { ["username"] = account, ["password"] = account };
                answer = await providers.PostAsync(page.QuerySelector("form")!.GetAttribute("action"), new FormUrlEncodedContent(fields), Cancel);
            }
            using (answer)
            {
                Assert.True(answer.StatusCode == HttpStatusCode.Found, $"The provider answered {(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync(Cancel)}");
                next = answer.Headers.Location!;
            }
        }
        using var callback = await site.Get(next.PathAndQuery);
        Assert.Equal((HttpStatusCode.Found, "/sign-in/complete"), (callback.StatusCode, callback.Headers.Location?.OriginalString));
        return await site.Get("/sign-in/complete");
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

    /// <summary>Signs in with an account that an identity already holds.</summary>
    public async Task SignIn(string provider, string account, string returnTo = "/")
    {
        using var answer = await Follow($"/sign-in/{provider}?returnTo={Uri.EscapeDataString(returnTo)}", account);
        Assert.Equal((HttpStatusCode.Found, returnTo), (answer.StatusCode, answer.Headers.Location?.OriginalString));
    }

    public async Task<string> Provision(string name) =>
        await site.Provision(await site.Page("/"), new Dictionary<string, string> { ["name"] = name });

    /// <summary>Submits a form of a page and returns the status.</summary>
    public async Task<HttpStatusCode> Submit(string page, string form, Dictionary<string, string>? values = null)
    {
        using var response = await site.Submit(await site.Page(page), form, values);
        return response.StatusCode;
    }

    public async Task<HttpResponseMessage> Submit(HttpResponseMessage page, string form, Dictionary<string, string>? values = null) =>
        await site.Submit(await Read(page), form, values);

    /// <summary>Creates an invitation and returns its path.</summary>
    public async Task<string> Invite(string organisation, string name)
    {
        using var response = await site.Submit(await site.Page(organisation + "/members"), "Invite a member", new Dictionary<string, string> { ["name"] = name });
        return new Uri((await Read(response)).QuerySelector(".invitation-link")!.TextContent).AbsolutePath;
    }

    public async Task<HttpResponseMessage> Accept(string invitation) => await site.Post(invitation + "/accept", new Dictionary<string, string>());

    /// <summary>Accepts an invitation and follows the progress page until the organisation opens. Returns its path.</summary>
    public async Task<string> Join(string invitation)
    {
        using var accepted = await Accept(invitation);
        Assert.True(accepted.StatusCode == HttpStatusCode.Found, $"The invitation answered {(int)accepted.StatusCode}.");
        return await site.Opened(accepted.Headers.Location!.OriginalString);
    }

    public async Task<HttpStatusCode> Status(string path)
    {
        using var response = await site.Get(path);
        return response.StatusCode;
    }

    public static async Task<IHtmlDocument> Read(HttpResponseMessage response) =>
        new HtmlParser().ParseDocument(await response.Content.ReadAsStringAsync(Cancel));

    public void Dispose()
    {
        site.Dispose();
        providers.Dispose();
    }
}

/// <summary>The board examples for signing in, linking and switching, through real OpenID Connect redirects.</summary>
[Verifies(typeof(SignInEndpoints), nameof(SignInEndpoints.MapChallenge)), Verifies(typeof(SignInEndpoints), nameof(SignInEndpoints.Check)), Verifies(typeof(SignInEndpoints), nameof(SignInEndpoints.Complete)), Verifies(typeof(SignInEndpoints), nameof(SignInEndpoints.Register)), Verifies(typeof(SignInEndpoints), nameof(SignInEndpoints.Link))]
[Verifies(typeof(ProviderSignIn), nameof(ProviderSignIn.AddProviders)), Verifies(typeof(ProviderSignIn), nameof(ProviderSignIn.Challenge)), Verifies(typeof(ProviderSignIn), nameof(ProviderSignIn.PendingAsync))]
[Verifies(typeof(MemberLookup), nameof(MemberLookup.FindAsync)), Verifies(typeof(MemberLookup), nameof(MemberLookup.LinkedProvidersAsync))]
[Verifies(typeof(RegisterIdentityHandler), nameof(RegisterIdentityHandler.Handle))]
public class SignInTests(SignInFixture app) : IClassFixture<SignInFixture>
{
    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    private static readonly Dictionary<string, string> OnlyMeridian = new() { ["providers"] = "meridian" };

    private async Task<int> Bindings(string provider, string name)
    {
        await using var session = app.Services.GetRequiredService<IControlPlaneStore>().QuerySession();
        var identities = (await session.Query<IdentityAccount>().Where(account => account.DisplayName == name).ToListAsync(Cancel)).Select(a => a.Id).ToArray();
        return (await session.Query<ProviderBinding>().Where(b => b.Provider == provider).ToListAsync(Cancel)).Count(b => identities.Contains(b.IdentityKey));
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
            Assert.Contains("first time", (await Person.Read(first)).Body!.TextContent);
        }
        Assert.DoesNotContain("Signed in as", (await ada.Site.Page("/")).Body!.TextContent);
        var name = "Ada " + Guid.NewGuid().ToString("N");
        await ada.Register("harbour", harbour, name);
        Assert.Contains("Signed in as " + name, (await ada.Site.Page("/")).Body!.TextContent);
        Assert.Equal(1, await Bindings("harbour", name));

        // The same email address at another provider is another account that nobody has used.
        using var other = app.NewPerson();
        using var second = await other.Follow("/sign-in/meridian", meridian);
        Assert.Contains("first time", (await Person.Read(second)).Body!.TextContent);
        Assert.Equal(0, await Bindings("meridian", name));
    }

    [Fact, Verifies(typeof(LinkProviderHandler), nameof(LinkProviderHandler.Handle))]
    public async Task ALinkedProviderOpensTheSameIdentityAndCannotMoveToAnother()
    {
        var (harbour, meridian) = (await app.NewAccount("harbour", "Ada"), await app.NewAccount("meridian", "Ada"));
        var name = "Ada " + Guid.NewGuid().ToString("N");
        using (var ada = app.NewPerson())
        {
            await ada.Register("harbour", harbour, name);
            await ada.Link("meridian", meridian);
            Assert.Contains("Linked: Harbour, Meridian", (await ada.Site.Page("/")).QuerySelector(".linked-providers")!.TextContent);
        }

        using var again = app.NewPerson();
        await again.SignIn("meridian", meridian);
        Assert.Contains("Signed in as " + name, (await again.Site.Page("/")).Body!.TextContent);

        // Ben proves that he controls Ada's Meridian account, but it already belongs to her identity.
        using var ben = app.NewPerson();
        var benName = "Ben " + Guid.NewGuid().ToString("N");
        await ben.Register("harbour", await app.NewAccount("harbour", "Ben"), benName);
        using var refused = await ben.Follow("/sign-in/meridian?link=true", meridian);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("Signed in as " + benName, (await ben.Site.Page("/")).Body!.TextContent);
        Assert.Equal((1, 0), (await Bindings("meridian", name), await Bindings("meridian", benName)));
    }

    [Fact, Verifies(typeof(Refusals), nameof(Refusals.AnswerAsync))]
    public async Task ALinkNeedsTheSessionThatStartedItAndTheAccountThatThePageShowed()
    {
        using var visitor = app.NewPerson();
        using (var closed = await visitor.Site.Get($"/orgs/{Guid.NewGuid():N}"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, closed.StatusCode);
            Assert.Contains("Sign in first", (await Person.Read(closed)).Body!.TextContent);
        }
        Assert.Equal(HttpStatusCode.Unauthorized, await visitor.Status("/sign-in/harbour?link=true"));
        Assert.Equal(HttpStatusCode.NotFound, await visitor.Status("/sign-in/unknown"));
        Assert.Equal(HttpStatusCode.BadRequest, await visitor.Status("/sign-in/complete"));
        // The address that starts the redirect answers a request that skipped the page's check with that page.
        using (var skipped = await visitor.Site.Get("/auth/harbour?link=true"))
            Assert.Equal((HttpStatusCode.Found, "/sign-in/harbour?link=true"), (skipped.StatusCode, skipped.Headers.Location?.OriginalString));

        using var ada = app.NewPerson();
        await ada.Register("harbour", await app.NewAccount("harbour", "Ada"), "Ada");
        var meridian = await app.NewAccount("meridian", "Ada");
        using var page = await ada.Follow("/sign-in/meridian?link=true", meridian);
        using (var tampered = await ada.Submit(page, "Link this sign-in", new() { ["account"] = Guid.NewGuid().ToString("N") }))
            Assert.Equal(HttpStatusCode.BadRequest, tampered.StatusCode);
        using (var changed = await ada.Submit(page, "Link this sign-in", new() { ["identity"] = Guid.NewGuid().ToString("N") }))
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        using (var late = await ada.Submit(page, "Link this sign-in")) Assert.Equal(HttpStatusCode.BadRequest, late.StatusCode);
        Assert.Equal("Linked: Harbour", (await ada.Site.Page("/")).QuerySelector(".linked-providers")!.TextContent);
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
            Assert.Equal(HttpStatusCode.Found, await ada.Submit(acme, "Set the sign-in policy", new(OnlyMeridian) { ["max-age"] = "60" }));
            Assert.Equal(HttpStatusCode.Found, await ada.Submit(birch, "Set the sign-in policy", new() { ["providers"] = "harbour" }));
        }

        using var again = app.NewPerson();
        await again.SignIn("harbour", harbour);
        using (var refused = await again.Site.Get(acme))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            var links = (await Person.Read(refused)).QuerySelectorAll("a[href^='/sign-in/']").Select(a => a.GetAttribute("href")).ToArray();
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
        await ben.Register("meridian", await app.NewAccount("meridian", "Ben"), "Ben", invitation);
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

        Assert.Equal(HttpStatusCode.Found, await ada.Submit(acme + "/members", "End the membership of Ben"));
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.OK), (await ben.Status(acme), await ben.Status(birch)));
        Assert.DoesNotContain("Ben", (await ada.Site.Page(acme + "/members")).Body!.TextContent);

        await NoLongerListed(ben, acme);
        Assert.NotNull((await ben.Site.Page("/")).QuerySelector($"a[href='{birch}']"));

        // He joins again through a new invitation, and is revoked again.
        var second = await ada.Invite(acme, "Ben");
        Assert.Equal(acme, await ben.Join(second));
        Assert.Equal(HttpStatusCode.OK, await ben.Status(acme));
        Assert.Equal(HttpStatusCode.Found, await ada.Submit(acme + "/members", "End the membership of Ben"));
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
        Assert.Equal(HttpStatusCode.Found, await ada.Submit(acme, "Add a unit", new() { ["name"] = "North" }));
        using var nadia = app.NewPerson();
        await nadia.Register("harbour", await app.NewAccount("harbour", "Nadia"), "Nadia");
        await nadia.Join(await ada.Invite(acme, "Nadia"));
        var north = (await ada.Site.Page(acme + "/members")).QuerySelectorAll("select[name='unit'] option").First(o => o.TextContent.Contains("North")).GetAttribute("value")!;
        Assert.Equal(HttpStatusCode.Found, await ada.Submit(acme + "/members", "Grant access", new() { ["role"] = "administrator", ["unit"] = north, ["scope"] = "subtree" }));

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
                new Onboarding.SetSignInPolicy(organisation, delegated.Id, ["harbour"], null, [new("harbour", DateTimeOffset.UtcNow)]), Cancel));
            await Assert.ThrowsAsync<AccessDeniedException>(() => bus.InvokeForTenantAsync(tenant,
                new RevokeMembership(organisation, delegated.Id, founder.Id), Cancel));
        }

        // Nadia may invite while she administers North. Once her membership ends, her open invitation joins nobody.
        var invitation = await nadia.Invite(acme, "Olga");
        Assert.Equal(HttpStatusCode.Found, await ada.Submit(acme + "/members", "End the membership of Nadia"));
        using var olga = app.NewPerson();
        await olga.Register("meridian", await app.NewAccount("meridian", "Olga"), "Olga");
        string progress;
        using (var accepted = await olga.Accept(invitation)) progress = accepted.Headers.Location!.OriginalString;
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await olga.Status(progress) == HttpStatusCode.OK && DateTime.UtcNow < deadline) await Task.Delay(100, Cancel);
        using (var rejected = await olga.Site.Get(progress))
        {
            Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
            Assert.Contains("can't add members any more", (await Person.Read(rejected)).Body!.TextContent);
        }
        // Only the person who is joining sees the progress page.
        Assert.Equal(HttpStatusCode.NotFound, await ada.Status(progress));
        Assert.Equal(2, (await Members(acme)).Length);
        Assert.Equal(acme, await olga.Join(await ada.Invite(acme, "Olga")));
    }
}
