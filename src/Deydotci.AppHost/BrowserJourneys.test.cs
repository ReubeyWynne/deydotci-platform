using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;
using Aspire.Hosting.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Xunit;
using static Microsoft.Playwright.Assertions;

namespace Deydotci.AppHost;

/// <summary>
/// The AppHost of local development with ports of its own and no stored data, and one browser. It runs beside a
/// developer's own copy without touching it. Set Platform__Container=true to test the image that the Dockerfile builds.
/// </summary>
public sealed class PlatformFixture : IAsyncLifetime
{
    private static readonly TimeSpan Startup = TimeSpan.FromMinutes(5);

    private readonly HttpClient admin = new();
    private DistributedApplication? app;
    private IPlaywright? playwright;
    private IBrowser? browser;
    private DirectoryInfo? webKeys;

    private static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>The first copy of the pages. Providers and the identity host send people back here.</summary>
    public Uri Site => app!.GetEndpoint("web", "http");

    /// <summary>The proxy in front of both copies of the pages. Browsers send it the same cookies, because they ignore the port.</summary>
    public Uri Proxy => app!.GetEndpoint("web-proxy", "http");

    private string Provider => app!.GetEndpoint("keycloak", "http").ToString().TrimEnd('/');

    public async ValueTask InitializeAsync()
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        limit.CancelAfter(Startup);
        var builder = await DistributedApplicationTestingBuilder.CreateAsync<Projects.Deydotci_AppHost>(["--Platform:Copies=2"], limit.Token);
        // A failed test saves the logs to files, so the test output stays readable.
        builder.Services.AddLogging(logging => logging.ClearProviders());
        foreach (var resource in builder.Resources)
            foreach (var volume in resource.Annotations.OfType<ContainerMountAnnotation>().Where(mount => mount.Type == ContainerMountType.Volume).ToArray())
            {
                resource.Annotations.Remove(volume);
                // The copies of the pages share their keys and must keep them when a test restarts one, so they get a folder of this run instead.
                if (!resource.Name.StartsWith("web")) continue;
                webKeys ??= Directory.CreateTempSubdirectory("deydotci-web-keys-");
                // The user of the container isn't the user of this process.
                if (!OperatingSystem.IsWindows()) webKeys.UnixFileMode = (UnixFileMode)0b111_111_111;
                resource.Annotations.Add(new ContainerMountAnnotation(webKeys.FullName, volume.Target, ContainerMountType.BindMount, isReadOnly: false));
            }
        app = await builder.BuildAsync(limit.Token);
        try
        {
            await app.StartAsync(limit.Token);
            await app.ResourceNotifications.WaitForResourceHealthyAsync("web-proxy", limit.Token);
        }
        catch
        {
            await SaveEvidenceAsync("startup");
            throw;
        }

        // BROWSER_PATH names an installed Chromium. Otherwise Playwright downloads its own on the first run.
        var installed = Environment.GetEnvironmentVariable("BROWSER_PATH");
        if (string.IsNullOrEmpty(installed)) Assert.Equal(0, Microsoft.Playwright.Program.Main(["install", "--only-shell", "chromium"]));
        playwright = await Playwright.CreateAsync();
        browser = await playwright.Chromium.LaunchAsync(new() { ExecutablePath = string.IsNullOrEmpty(installed) ? null : installed });
    }

    /// <summary>A browser profile of its own, with no cookies at the platform or at a provider.</summary>
    public async Task<IPage> NewPersonAsync()
    {
        var context = await browser!.NewContextAsync(new() { BaseURL = Site.ToString() });
        // DATASTAR_PATH names a copy of Datastar, for a machine that can't reach its CDN.
        if (Environment.GetEnvironmentVariable("DATASTAR_PATH") is { Length: > 0 } datastar)
            await context.RouteAsync("**/bundles/datastar.js", route => route.FulfillAsync(new()
            {
                Path = datastar, ContentType = "text/javascript", Headers = new Dictionary<string, string> { ["Access-Control-Allow-Origin"] = "*" },
            }));
        var page = await context.NewPageAsync();
        await page.GotoAsync("/");
        return page;
    }

    /// <summary>Ends a host at once, as a crash does. It can't close its connections or finish a request.</summary>
    public async Task KillAsync(string host)
    {
        Assert.True(app!.ResourceNotifications.TryGetCurrentState(host, out var state));
        object? Property(string name) => state.Snapshot.Properties.FirstOrDefault(property => property.Name == name)?.Value;
        if (Property("container.id") is string container)
        {
            using var docker = System.Diagnostics.Process.Start("docker", ["kill", container]);
            await docker.WaitForExitAsync(Cancel);
            Assert.Equal(0, docker.ExitCode);
        }
        else
        {
            using var process = System.Diagnostics.Process.GetProcessById(Convert.ToInt32(Property("executable.pid"), System.Globalization.CultureInfo.InvariantCulture));
            process.Kill();
        }
        await app.ResourceNotifications.WaitForResourceAsync(host, KnownResourceStates.TerminalStates, Cancel);
    }

    public async Task StartAsync(string host)
    {
        var result = await app!.ResourceCommands.ExecuteCommandAsync(host, KnownResourceCommands.StartCommand, Cancel);
        Assert.True(result.Success, $"{host} didn't start: {result.Message}");
        await app.ResourceNotifications.WaitForResourceHealthyAsync(host, Cancel);
    }

    /// <summary>Restarts a host. A container is replaced by a new one, so it keeps only what it stored outside itself.</summary>
    public async Task RestartAsync(string host)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Cancel);
        limit.CancelAfter(TimeSpan.FromMinutes(1));
        var result = await app!.ResourceCommands.ExecuteCommandAsync(host, KnownResourceCommands.RestartCommand, limit.Token);
        Assert.True(result.Success, $"{host} didn't restart: {result.Message}");
        await app.ResourceNotifications.WaitForResourceHealthyAsync(host, limit.Token);
    }

    /// <summary>Adds an account with its own username to a realm. The password is the username.</summary>
    public async Task<string> NewAccountAsync(string realm, string name)
    {
        var username = $"{name.ToLowerInvariant()}-{Guid.NewGuid():N}"[..20];
        using var created = await SendAsync(HttpMethod.Post, $"{realm}/users", new
        {
            username, enabled = true, emailVerified = true, email = $"{username}@example.com", firstName = name, lastName = "Test",
            credentials = new[] { new { type = "password", value = username, temporary = false } },
        });
        return username;
    }

    /// <summary>
    /// Makes a realm state the same time for every sign-in, as if the person had signed in then. Disposing the answer
    /// restores the real time.
    /// </summary>
    public async Task<IAsyncDisposable> SignInsHappenedAtAsync(string realm, DateTimeOffset at)
    {
        var client = $"{realm}/clients/{await FindAsync($"{realm}/clients", "clientId", "deydotci")}";
        // The built-in "basic" scope states the real time. With both in place, Keycloak picks either one at random.
        var basic = $"{client}/default-client-scopes/{await FindAsync($"{client}/default-client-scopes", "name", "basic")}";
        (await SendAsync(HttpMethod.Delete, basic)).Dispose();
        using var created = await SendAsync(HttpMethod.Post, $"{client}/protocol-mappers/models", new
        {
            name = "earlier sign-in", protocol = "openid-connect", protocolMapper = "oidc-hardcoded-claim-mapper",
            config = new Dictionary<string, string>
            {
                ["claim.name"] = "auth_time", ["claim.value"] = at.ToUnixTimeSeconds().ToString(), ["jsonType.label"] = "long", ["id.token.claim"] = "true",
            },
        });
        var mapper = $"{client}/protocol-mappers/models/{created.Headers.Location!.Segments[^1]}";
        return new Restore(async () =>
        {
            (await SendAsync(HttpMethod.Delete, mapper)).Dispose();
            (await SendAsync(HttpMethod.Put, basic)).Dispose();
        });
    }

    private async Task<string> FindAsync(string list, string property, string value)
    {
        using var answer = await SendAsync(HttpMethod.Get, list);
        return (await answer.Content.ReadFromJsonAsync<JsonElement>(Cancel)).EnumerateArray()
            .Single(item => item.GetProperty(property).GetString() == value).GetProperty("id").GetString()!;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null)
    {
        // Keycloak's admin tokens last a minute, so each call asks for one.
        using var signIn = await admin.PostAsync($"{Provider}/realms/master/protocol/openid-connect/token", new FormUrlEncodedContent(
            new Dictionary<string, string> { ["grant_type"] = "password", ["client_id"] = "admin-cli", ["username"] = "admin", ["password"] = "admin" }), Cancel);
        var token = (await signIn.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<JsonElement>(Cancel)).GetProperty("access_token").GetString();
        using var request = new HttpRequestMessage(method, $"{Provider}/admin/realms/{path}") { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await admin.SendAsync(request, Cancel)).EnsureSuccessStatusCode();
    }

    /// <summary>Saves every open page and every resource's log to TestResults/browser, for a test that failed.</summary>
    public async Task SaveEvidenceAsync(string test)
    {
        var folder = Directory.CreateDirectory(Path.Combine(Projects.Deydotci_AppHost.ProjectPath, "..", "..", "TestResults", "browser", test)).FullName;
        foreach (var resource in new[] { "web", "web-2", "web-proxy", "identity", "platform", "platform-2", "api-proxy", "postgres", "keycloak", "openbao" })
        {
            // Aspire keeps the log under the name of the running instance, such as platform-abcdefgh.
            if (!app!.ResourceNotifications.TryGetCurrentState(resource, out var state)) continue;
            var lines = new List<string>();
            await foreach (var batch in app.Services.GetRequiredService<ResourceLoggerService>().GetAllAsync(state.ResourceId))
                lines.AddRange(batch.Select(line => line.Content));
            await File.WriteAllLinesAsync(Path.Combine(folder, resource + ".log"), lines);
        }
        // The logs come first, because a page that never finishes loading can't be saved.
        foreach (var (index, page) in (browser?.Contexts ?? []).SelectMany(context => context.Pages).Index())
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"page-{index}.png"), FullPage = true });
    }

    public async ValueTask ClosePeopleAsync()
    {
        foreach (var context in browser!.Contexts.ToArray()) await context.CloseAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (browser is not null) await browser.DisposeAsync();
        playwright?.Dispose();
        admin.Dispose();
        if (app is not null) await app.DisposeAsync();
        webKeys?.Delete(recursive: true);
    }

    private sealed class Restore(Func<Task> undo) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await undo();
    }
}

/// <summary>Lets every class of browser tests use one running setup.</summary>
[CollectionDefinition(Name)]
public sealed class BrowserTests : ICollectionFixture<PlatformFixture>
{
    public const string Name = "Browser tests";
}

/// <summary>
/// What only a browser can prove: the redirects, cookies, forms and links that carry a person between the platform and
/// a real provider. The rules behind each page have their own checks in Deydotci.Platform.
/// </summary>
[Collection(BrowserTests.Name)]
[Trait("Category", "slow")]
public sealed class BrowserJourneys(PlatformFixture platform) : IAsyncLifetime
{
    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (TestContext.Current.TestState?.Result == TestResult.Failed) await platform.SaveEvidenceAsync(TestContext.Current.TestMethod!.MethodName);
        await platform.ClosePeopleAsync();
    }

    internal static ILocator Form(IPage page, string name) => page.GetByRole(AriaRole.Form, new() { Name = name, Exact = true });

    internal static ILocator Link(IPage page, string name) => page.GetByRole(AriaRole.Link, new() { Name = name, Exact = true });

    internal static Task OpenAccountMenu(IPage page) => page.Locator(".dc-account > button").ClickAsync();

    internal static async Task Submit(IPage page, string form, string button, params (string Label, string Value)[] fields)
    {
        foreach (var (label, value) in fields) await Form(page, form).GetByLabel(label, new() { Exact = true }).FillAsync(value);
        await Form(page, form).GetByRole(AriaRole.Button, new() { Name = button, Exact = true }).ClickAsync();
    }

    /// <summary>Fills in the provider's own login page. A repeated sign-in keeps the username and asks for the password.</summary>
    internal static async Task LogIn(IPage page, string realm, string account)
    {
        await Expect(page).ToHaveURLAsync(new Regex($"/realms/{realm}/"));
        var username = page.Locator("input#username");
        await Expect(page.Locator("input#password")).ToBeVisibleAsync();
        if (await username.IsVisibleAsync()) await username.FillAsync(account);
        await page.Locator("input#password").FillAsync(account);
        await page.Locator("#kc-login").ClickAsync();
    }

    /// <summary>Follows the provider's own link on an invitation. Everywhere else, a work email address leads to the provider.</summary>
    internal static async Task ChooseProvider(IPage page, string provider)
    {
        if (new Uri(page.Url).AbsolutePath.StartsWith("/invitations/", StringComparison.Ordinal))
        {
            await Link(page, $"Sign in with {provider}").ClickAsync();
            return;
        }
        await Link(page, "Sign in").ClickAsync();
        await FindProvider(page, provider);
    }

    /// <summary>Fills in the identity host's page, which asks for a work email address.</summary>
    internal static Task FindProvider(IPage page, string provider) =>
        Submit(page, "Find your sign-in", "Continue", ("Work email address", $"someone@{provider.ToLowerInvariant()}.example"));

    /// <summary>Signs in with a new account at the provider, and creates an identity for it. Returns the account.</summary>
    internal static async Task<string> Register(PlatformFixture platform, IPage page, string provider, string name)
    {
        var account = await platform.NewAccountAsync(provider.ToLowerInvariant(), name);
        await ChooseProvider(page, provider);
        await LogIn(page, provider.ToLowerInvariant(), account);
        await Submit(page, "Create your account", "Create account");
        return account;
    }

    internal static async Task<string> Provision(IPage page, string name)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = "Provision organisation", Exact = true }).ClickAsync();
        await Submit(page, "Provision a root organisation", "Provision", ("Organisation name", name));
        await Expect(Link(page, "Overview")).ToBeVisibleAsync(new() { Timeout = 30_000 });
        return new Uri(page.Url).AbsolutePath;
    }

    internal static async Task OpenDrawerAndSubmit(IPage page, string trigger, string form, string button, params (string Label, string Value)[] fields)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = trigger, Exact = true }).ClickAsync();
        await Submit(page, form, button, fields);
    }

    [Fact]
    public async Task AnInvitedPersonSignsInAtTheProviderAndReturnsToTheInvitation()
    {
        var ada = await platform.NewPersonAsync();
        await Register(platform, ada, "Harbour", "Ada");
        var acme = await Provision(ada, "Acme");
        await Link(ada, "Members").ClickAsync();
        await OpenDrawerAndSubmit(ada, "Invite member", "Invite a member", "Create invitation", ("Name of the person to invite", "Ben"));
        var invitation = await ada.Locator(".invitation-link").InnerTextAsync();

        var ben = await platform.NewPersonAsync();
        await ben.GotoAsync(invitation);
        await Register(platform, ben, "Harbour", "Ben");
        await Expect(ben.GetByText("You are invited as Ben.")).ToBeVisibleAsync();
        await Submit(ben, "Accept the invitation", "Accept the invitation");
        await Expect(ben).ToHaveURLAsync(new Regex(Regex.Escape(acme) + "$"), new() { Timeout = 30_000 });
        await Expect(ben.GetByText("No grants", new() { Exact = true })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task AnOrganisationThatNeedsAnotherProviderSendsThePersonThereAndBack()
    {
        var ada = await platform.NewPersonAsync();
        await Register(platform, ada, "Meridian", "Ada");
        var birch = await Provision(ada, "Birch");
        await OpenAccountMenu(ada);
        await Link(ada, "Profile").ClickAsync();
        await Expect(ada.GetByText("Harbour")).ToHaveCountAsync(0);
        await Link(ada, "Link another sign-in").ClickAsync();
        await FindProvider(ada, "Harbour");
        await LogIn(ada, "harbour", await platform.NewAccountAsync("harbour", "Ada"));
        await Submit(ada, "Link this sign-in", "Link this sign-in");
        await Expect(ada.GetByText("Linked: Harbour, Meridian")).ToBeVisibleAsync();

        await ada.GotoAsync(birch);
        await ada.GetByRole(AriaRole.Button, new() { Name = "Edit policy", Exact = true }).ClickAsync();
        await Form(ada, "Set the sign-in policy").GetByLabel("Accepted sign-ins").SelectOptionAsync("Only Harbour");
        await Submit(ada, "Set the sign-in policy", "Save policy");
        await Expect(ada.Locator("#org-policy")).ToContainTextAsync("Harbour");

        // Signing out ends the platform's session only. Meridian still knows the browser, so it shows no login page.
        await OpenAccountMenu(ada);
        await Submit(ada, "Sign out", "Sign out");
        await ChooseProvider(ada, "Meridian");
        await Expect(ada.Locator(".dc-account-name")).ToBeVisibleAsync();
        await ada.GotoAsync(birch);
        await Expect(ada.GetByText("This organisation doesn't accept the way you signed in.")).ToBeVisibleAsync();
        await Expect(Link(ada, "Sign in with Meridian")).ToHaveCountAsync(0);
        await Link(ada, "Sign in with Harbour").ClickAsync();
        await Expect(ada).ToHaveURLAsync(new Regex(Regex.Escape(birch) + "$"));
        await Expect(Link(ada, "Overview")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ARestartOfTheHostsSignsNobodyOut()
    {
        var ada = await platform.NewPersonAsync();
        await Register(platform, ada, "Harbour", "Ada");
        await Expect(ada.Locator(".dc-account-name")).ToBeVisibleAsync();
        await platform.RestartAsync("identity");
        await platform.RestartAsync("web");

        await ada.ReloadAsync();
        await Expect(ada.Locator(".dc-account-name")).ToBeVisibleAsync();
        // Without the pages' own cookie, only the session at the identity host can bring Ada back without a login page.
        await ada.Context.ClearCookiesAsync(new() { NameRegex = new Regex("^deydotci(C[0-9]+)?$") });
        await ada.ReloadAsync();
        await Expect(ada.Locator(".dc-account-name")).ToHaveCountAsync(0);
        await ada.GotoAsync("/sign-in");
        await Expect(ada.Locator(".dc-account-name")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ANightShiftIsRecordedApprovedAndCorrectedWithTheBrowsersOwnDateAndTimeFields()
    {
        var mia = await platform.NewPersonAsync();
        await Register(platform, mia, "Meridian", "Mia");
        await Provision(mia, "Cedar");
        await OpenDrawerAndSubmit(mia, "Add employer", "Add an employer", "Add employer");
        await Expect(mia.Locator(".employer")).ToContainTextAsync("Cedar");
        await Link(mia, "Workforce").ClickAsync();
        await OpenDrawerAndSubmit(mia, "Register worker", "Register a worker", "Register worker", ("Name", "Nell"), ("First day", "2026-01-05"));
        await Expect(Link(mia, "Nell")).ToBeVisibleAsync();
        await Link(mia, "Nell").ClickAsync();
        await mia.GetByRole(AriaRole.Button, new() { Name = "Record time", Exact = true }).ClickAsync();
        await Submit(mia, "Record time in the employment with Cedar from 5 Jan 2026", "Record time",
            ("Day", "2026-01-14"), ("Start", "22:00"), ("End", "06:00"), ("Break in minutes", "30"));
        await Expect(mia.Locator(".entry")).ToContainTextAsync("22:00 to 06:00 next day");
        await mia.GetByRole(AriaRole.Button, new() { Name = "Approve", Exact = true }).ClickAsync();
        await Expect(mia.Locator(".approved")).ToContainTextAsync("7 h 30 min");

        // The correction starts from the recorded values, so only the wrong one needs an answer.
        await Link(mia, "Nell").ClickAsync();
        await mia.GetByRole(AriaRole.Button, new() { Name = "Correct", Exact = true }).ClickAsync();
        await Submit(mia, "Correct this time", "Save correction", ("Break in minutes", "45"));
        await Expect(mia.Locator(".changes")).ToContainTextAsync("Corrected");
        await Link(mia, "Back to the week").ClickAsync();
        await Expect(mia.Locator(".waiting")).ToContainTextAsync("7 h 15 min");
    }

    /// <summary>Each step starts from the page that the last one left, because a patch must bring every part up to date.</summary>
    [Fact]
    public async Task TheWorkerPageStaysCorrectThroughSeveralEditsWithoutAReload()
    {
        var ada = await platform.NewPersonAsync();
        await Register(platform, ada, "Harbour", "Ada");
        await Provision(ada, "Birch");
        await OpenDrawerAndSubmit(ada, "Add employer", "Add an employer", "Add employer");
        await Expect(ada.Locator(".employer")).ToHaveCountAsync(1);
        await OpenDrawerAndSubmit(ada, "Add unit", "Add a unit", "Add unit", ("Unit name", "North"));
        await Expect(ada.GetByText("North", new() { Exact = true }).First).ToBeVisibleAsync();
        await Link(ada, "Workforce").ClickAsync();
        await OpenDrawerAndSubmit(ada, "Register worker", "Register a worker", "Register worker", ("Name", "Nell"), ("First day", "2026-01-05"));
        await Link(ada, "Nell").ClickAsync();
        await ada.WaitForURLAsync(new Regex("/workers/[0-9a-f]{32}$"));
        var loads = 0;
        ada.Load += (_, _) => loads++;

        await ada.GetByRole(AriaRole.Button, new() { Name = "Move unit", Exact = true }).ClickAsync();
        const string move = "Move within the employment with Birch from 5 Jan 2026";
        await Form(ada, move).GetByLabel("New unit").SelectOptionAsync(new SelectOptionValue { Index = 1 });
        await Submit(ada, move, "Move worker", ("First day there", "2026-01-06"));
        await Expect(ada.Locator("#page-subtitle")).ToContainTextAsync("Unit: North");

        // The page had nothing to reveal when it loaded.
        await OpenDrawerAndSubmit(ada, "Record detail", "Record a confidential detail", "Save detail", ("New value", "1 High Street"));
        await Expect(ada.Locator("form[aria-label='Record a confidential detail'] input[name=value]")).ToHaveValueAsync("");
        await ada.GetByRole(AriaRole.Button, new() { Name = "Reveal detail", Exact = true }).ClickAsync();
        await Submit(ada, "Reveal a confidential detail", "Reveal");
        await Expect(ada.Locator(".disclosed")).ToHaveTextAsync("1 High Street");

        await OpenDrawerAndSubmit(ada, "End employment", "End the employment with Birch from 5 Jan 2026", "End employment", ("Last day of the employment", "2026-02-27"));
        await ada.GetByRole(AriaRole.Button, new() { Name = "Correct last day", Exact = true }).ClickAsync();
        var correction = ada.GetByRole(AriaRole.Alertdialog, new() { Name = "Correct the last day", Exact = true });
        await Expect(correction.GetByLabel("Last day of the employment")).ToHaveValueAsync("2026-02-27");
        Assert.Equal(0, loads);
    }

    [Fact]
    public async Task AnOldSignInMustBeRepeatedAtTheProviderBeforeADetailIsRevealed()
    {
        var mia = await platform.NewPersonAsync();
        string account;
        await using (await platform.SignInsHappenedAtAsync("meridian", DateTimeOffset.UtcNow.AddMinutes(-11)))
            account = await Register(platform, mia, "Meridian", "Mia");

        var cedar = await Provision(mia, "Cedar");
        await OpenDrawerAndSubmit(mia, "Add employer", "Add an employer", "Add employer");
        await Expect(mia.Locator(".employer")).ToContainTextAsync("Cedar");
        await Link(mia, "Workforce").ClickAsync();
        await OpenDrawerAndSubmit(mia, "Register worker", "Register a worker", "Register worker", ("Name", "Nell"), ("First day", "2026-01-05"));
        await Expect(Link(mia, "Nell")).ToBeVisibleAsync();
        await Link(mia, "Nell").ClickAsync();

        // Inline micro-editor for employee number works directly inside the employment section without a modal.
        await mia.GetByRole(AriaRole.Button, new() { Name = "Set", Exact = true }).ClickAsync();
        await Submit(mia, "Set the number for the employment with Cedar from 5 Jan 2026", "Save number", ("Employee number", "EMP-42"));
        await Expect(mia.Locator(".employee-number")).ToContainTextAsync("EMP-42");

        // Contract and confidential details open in contextual drawers.
        await OpenDrawerAndSubmit(mia, "Add contract", "Add a contract to the employment with Cedar from 5 Jan 2026", "Add contract", ("Weekly hours", "37.5"));
        await Expect(mia.Locator(".contracts")).ToContainTextAsync("Permanent");
        await mia.GetByRole(AriaRole.Button, new() { Name = "Record detail", Exact = true }).ClickAsync();
        await Form(mia, "Record a confidential detail").GetByLabel("Detail").SelectOptionAsync("Bank account");
        await Submit(mia, "Record a confidential detail", "Save detail", ("New value", "GB00 TEST 1234"));
        await Expect(mia.GetByLabel("Hidden")).ToHaveCountAsync(1);
        await Expect(mia.GetByRole(AriaRole.Button, new() { Name = "Reveal detail", Exact = true })).ToHaveCountAsync(0);
        var worker = mia.Url;

        // Mia still has a session at Meridian, and the provider asks for her password all the same.
        await Link(mia, "Sign in again with Meridian").ClickAsync();
        await LogIn(mia, "meridian", account);
        await Expect(mia).ToHaveURLAsync(worker);

        await mia.GetByRole(AriaRole.Button, new() { Name = "Reveal detail", Exact = true }).ClickAsync();
        await Submit(mia, "Reveal a confidential detail", "Reveal");
        await Expect(mia.Locator(".disclosed")).ToHaveTextAsync("GB00 TEST 1234");
        await mia.GetByRole(AriaRole.Button, new() { Name = "Hide it", Exact = true }).ClickAsync();
        await Expect(mia.GetByLabel("Hidden")).ToHaveCountAsync(1);
        await Expect(mia.GetByText("GB00 TEST 1234")).ToHaveCountAsync(0);

        await Link(mia, "Audit").ClickAsync();
        await Expect(mia).ToHaveURLAsync(new Regex(Regex.Escape(cedar) + "/disclosures$"));
        await Expect(mia.Locator("tbody tr")).ToHaveCountAsync(1);
        await Expect(mia.Locator("tbody tr")).ToContainTextAsync("Revealed");
    }

    [Fact]
    public async Task TheDesignSystemLoadsFontsSwitchesModesPreservesInlineErrorsAndNeverOverflows()
    {
        var ada = await platform.NewPersonAsync();
        await Register(platform, ada, "Harbour", "Ada");
        await Provision(ada, "Ledger");
        await OpenDrawerAndSubmit(ada, "Add employer", "Add an employer", "Add employer");
        await Expect(ada.Locator(".employer")).ToContainTextAsync("Ledger");

        // Embedded OFL fonts load cleanly.
        var loadedFonts = await ada.EvaluateAsync<string[]>(
            "async () => { await document.fonts.ready; return [...document.fonts].filter(f => f.status === 'loaded').map(f => f.family); }");
        Assert.Contains(loadedFonts, f => f.Contains("Newsreader", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(loadedFonts, f => f.Contains("Instrument Sans", StringComparison.OrdinalIgnoreCase));

        // Inline Datastar validation refusal stays inside the open drawer without wiping input.
        await ada.GetByRole(AriaRole.Button, new() { Name = "Add unit", Exact = true }).ClickAsync();
        var unitForm = Form(ada, "Add a unit");
        await unitForm.GetByLabel("Unit name").FillAsync("   ");
        await unitForm.GetByRole(AriaRole.Button, new() { Name = "Add unit", Exact = true }).ClickAsync();
        await Expect(unitForm.Locator(".dc-form-error")).Not.ToBeEmptyAsync();
        await Expect(unitForm.GetByLabel("Unit name")).ToHaveValueAsync("   ");
        await ada.GetByRole(AriaRole.Button, new() { Name = "Close", Exact = true }).ClickAsync();

        // One button cycles the colour mode, and names the current one.
        foreach (var (mode, theme) in new[] { ("System", "light"), ("Light", "dark") })
        {
            await ada.GetByRole(AriaRole.Button, new() { Name = $"Theme: {mode}", Exact = true }).ClickAsync();
            await Expect(ada.Locator("html")).ToHaveAttributeAsync("data-theme", theme);
        }

        // Zero horizontal overflow across desktop and phone viewports.
        foreach (var (width, height) in new[] { (1440, 900), (1366, 768), (390, 844) })
        {
            await ada.SetViewportSizeAsync(width, height);
            var metrics = await ada.EvaluateAsync<int[]>("() => [document.documentElement.scrollWidth, window.innerWidth]");
            Assert.True(metrics[0] <= metrics[1] + 1, $"Horizontal overflow detected at {width}x{height}: scrollWidth={metrics[0]}, innerWidth={metrics[1]}.");
        }
    }
    /// <summary>The visible controls whose text or icon sits more than two pixels above or below the middle.</summary>
    private const string OffCentre = """
        () => [...document.querySelectorAll('button, .ui-btn, .dc-week-nav a, .dc-nav-link')].filter(control => {
          if (!control.checkVisibility() || control.closest('dialog, [popover]')) return false;
          const box = control.getBoundingClientRect(), parts = [];
          const texts = document.createTreeWalker(control, NodeFilter.SHOW_TEXT);
          while (texts.nextNode()) {
            if (texts.currentNode.parentElement.closest('.dc-visually-hidden')) continue;
            const range = document.createRange();
            range.selectNodeContents(texts.currentNode);
            parts.push(...range.getClientRects());
          }
          parts.push(...[...control.querySelectorAll('svg')].map(icon => icon.getBoundingClientRect()).filter(icon => icon.width > 0));
          if (parts.length === 0) return false;
          const middle = (Math.min(...parts.map(part => part.top)) + Math.max(...parts.map(part => part.bottom))) / 2;
          return Math.abs(middle - (box.top + box.bottom) / 2) > 2;
        }).map(control => control.textContent)
        """;

    [Fact]
    public async Task TheShellSwitchesOrganisationsAndKeepsItsControlsCentredAndInReachOfAThumb()
    {
        var ada = await platform.NewPersonAsync();
        await Register(platform, ada, "Harbour", "Ada");
        var alder = await Provision(ada, "Alder");
        await ada.GotoAsync("/");
        await Provision(ada, "Birch");

        // The organisation's name opens a search of the others. Enter opens the best match.
        await ada.GetByRole(AriaRole.Button, new() { Name = "Birch", Exact = true }).ClickAsync();
        var others = ada.Locator("#org-finder").GetByRole(AriaRole.Option);
        await Expect(others).ToHaveTextAsync(["Alder", "All organisations"]);
        await ada.Keyboard.TypeAsync("ald");
        await ada.Keyboard.PressAsync("Enter");
        await Expect(ada).ToHaveURLAsync(new Regex(Regex.Escape(alder) + "$"));

        // Ctrl+K finds areas and organisations, once the new document's script has run.
        await ada.WaitForLoadStateAsync();
        await ada.Keyboard.PressAsync("Control+k");
        await ada.Keyboard.TypeAsync("bir");
        await Expect(ada.Locator("#jump-finder").GetByRole(AriaRole.Option)).ToHaveTextAsync(["Birch"]);
        // Escape first clears the search, as in any search field, and then closes it.
        await ada.Keyboard.PressAsync("Escape");
        await Expect(ada.Locator("#jump-finder input")).ToHaveValueAsync("");
        await ada.Keyboard.PressAsync("Escape");
        await Expect(ada.Locator("#jump-finder")).ToBeHiddenAsync();

        // Pointing opens the account menu, a click keeps it open, and leaving closes one that nobody clicked.
        var menu = ada.Locator("#account-menu");
        var away = ada.GetByRole(AriaRole.Heading, new() { Level = 1 });
        await ada.Locator(".dc-account > button").HoverAsync();
        await Expect(menu).ToBeVisibleAsync();
        await away.HoverAsync();
        await Expect(menu).ToBeHiddenAsync();
        await OpenAccountMenu(ada);
        await Expect(menu).ToBeVisibleAsync();
        await ada.Keyboard.PressAsync("Escape");

        foreach (var (width, height) in new[] { (1440, 900), (390, 844) })
        {
            await ada.SetViewportSizeAsync(width, height);
            foreach (var path in new[] { "/", "/profile", alder, alder + "/members", alder + "/workers", alder + "/time" })
            {
                await ada.GotoAsync(path);
                Assert.Empty(await ada.EvaluateAsync<string[]>(OffCentre));
            }
        }

        // On a phone, the areas and all of the page's actions sit in the lower part of the screen.
        await ada.GotoAsync(alder + "/members");
        foreach (var control in new[]
        {
            Link(ada, "Workforce"),
            ada.GetByRole(AriaRole.Button, new() { Name = "Grant access", Exact = true }),
            ada.GetByRole(AriaRole.Button, new() { Name = "Invite member", Exact = true }),
        })
            Assert.True((await control.BoundingBoxAsync())!.Y > 844 * 2 / 3);
    }
}
