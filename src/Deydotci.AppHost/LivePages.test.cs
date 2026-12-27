using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Playwright;
using Xunit;
using static Deydotci.AppHost.BrowserJourneys;
using static Microsoft.Playwright.Assertions;

namespace Deydotci.AppHost;

/// <summary>
/// The live members and workforce pages in a real browser, with two copies of the pages and two of the API behind proxies. The rules behind
/// the stream have their own checks in Deydotci.Platform and Deydotci.Web.
/// </summary>
[Collection(BrowserTests.Name)]
[Trait("Category", "slow")]
public sealed class LivePages(PlatformFixture platform) : IAsyncLifetime
{
    private const string Draft = "Half a na";

    private static readonly string[] Roles = ["Workforce reader", "Workforce editor", "Confidential reader", "Administrator"];

    /// <summary>The proxies check each copy once a second, so they leave out a stopped copy after this time.</summary>
    private static readonly TimeSpan ProxyNotices = TimeSpan.FromSeconds(4);

    /// <summary>
    /// A browser opens a stream again within 1.5 seconds of its end. It can reach a crashed copy before the proxy notices.
    /// Aspire then holds the connection without an answer, and the proxy gives up after 30 seconds.
    /// </summary>
    private static readonly LocatorAssertionsToHaveCountOptions Soon = new() { Timeout = 45_000 };

    private int changes;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (TestContext.Current.TestState?.Result == TestResult.Failed) await platform.SaveEvidenceAsync(TestContext.Current.TestMethod!.MethodName);
        await platform.ClosePeopleAsync();
    }

    /// <summary>
    /// Opens the members of a new organisation twice through the proxy: one tab that only watches, with a half-written
    /// form, and one that makes the changes. The organisation has one other member, Ben.
    /// </summary>
    private async Task<(IPage Watching, IPage Changing)> OpenMembers(string organisation)
    {
        var changing = await platform.NewPersonAsync();
        await Register(platform, changing, "Harbour", "Ada");
        var path = await Provision(changing, organisation);
        await Link(changing, "Members").ClickAsync();
        await OpenDrawerAndSubmit(changing, "Invite member", "Invite a member", "Create invitation", ("Name of the person to invite", "Ben"));
        var ben = await platform.NewPersonAsync();
        await ben.GotoAsync(await changing.Locator(".invitation-link").InnerTextAsync());
        await Register(platform, ben, "Harbour", "Ben");
        await Submit(ben, "Accept the invitation", "Accept the invitation");
        await Expect(ben).ToHaveURLAsync(new Regex(Regex.Escape(path) + "$"), new() { Timeout = 30_000 });

        var members = new Uri(platform.Proxy, path + "/members").ToString();
        await changing.GotoAsync(members);
        var watching = await changing.Context.NewPageAsync();
        await watching.GotoAsync(members);
        await watching.GetByRole(AriaRole.Button, new() { Name = "Invite member", Exact = true }).ClickAsync();
        await watching.GetByLabel("Name of the person to invite").FillAsync(Draft);
        await Expect(Grants(watching)).ToHaveCountAsync(0);
        return (watching, changing);
    }

    private static ILocator Grants(IPage page) => page.Locator("#member-list").GetByRole(AriaRole.Button, new() { Name = "Revoke", Exact = true });

    private static async Task GrantToBen(IPage page, string role)
    {
        await page.GetByRole(AriaRole.Button, new() { Name = "Grant", Exact = true }).ClickAsync();
        var form = Form(page, "Grant access");
        // Ben's own button chose Ben, also after an earlier grant emptied the form.
        await Expect(form.GetByLabel("Member", new() { Exact = true }).Locator("option:checked")).ToHaveTextAsync("Ben");
        await form.GetByLabel("Role", new() { Exact = true }).SelectOptionAsync(role);
        await Submit(page, "Grant access", "Grant access");
    }

    private async Task ChangeGrant(IPage changing)
    {
        await changing.ReloadAsync();
        await GrantToBen(changing, Roles[changes % Roles.Length]);
        changes++;
        await Expect(Grants(changing)).ToHaveCountAsync(changes);
    }

    /// <summary>Gives Ben one more grant, and expects it in the other tab without a reload.</summary>
    private async Task ChangeReaches(IPage watching, IPage changing)
    {
        await ChangeGrant(changing);
        await Expect(Grants(watching)).ToHaveCountAsync(changes, Soon);
        await Expect(watching.GetByLabel("Name of the person to invite")).ToHaveValueAsync(Draft);
    }

    [Fact]
    public async Task AnOpenPageStaysCurrentWhileEachCopyCrashesAndWhileAReleaseReplacesThemAll()
    {
        var (watching, changing) = await OpenMembers("Spruce");
        var loads = 0;
        watching.Load += (_, _) => loads++;
        await ChangeReaches(watching, changing);

        foreach (var host in new[] { "web", "web-2", "platform", "platform-2" })
        {
            await platform.KillAsync(host);
            await Task.Delay(ProxyNotices, TestContext.Current.CancellationToken);
            await ChangeReaches(watching, changing);
            await platform.StartAsync(host);
            await Task.Delay(ProxyNotices, TestContext.Current.CancellationToken);
        }

        foreach (var host in new[] { "platform", "platform-2", "web", "web-2" })
        {
            await platform.RestartAsync(host);
            await Task.Delay(ProxyNotices, TestContext.Current.CancellationToken);
            await ChangeReaches(watching, changing);
        }
        Assert.Equal(0, loads);
        await Expect(watching.Locator("#live-status")).ToBeEmptyAsync();
    }

    [Fact]
    public async Task ANewWorkerAppearsBesideAHalfFilledForm()
    {
        var changing = await platform.NewPersonAsync();
        await Register(platform, changing, "Harbour", "Ada");
        var path = await Provision(changing, "Hazel");
        await OpenDrawerAndSubmit(changing, "Add employer", "Add an employer", "Add employer");
        await Expect(changing.Locator(".employer")).ToHaveCountAsync(1);
        await changing.GotoAsync(new Uri(platform.Proxy, path + "/workers").ToString());
        var watching = await changing.Context.NewPageAsync();
        await watching.GotoAsync(changing.Url);
        await watching.GetByRole(AriaRole.Button, new() { Name = "Register worker", Exact = true }).First.ClickAsync();
        var name = Form(watching, "Register a worker").GetByLabel("Name", new() { Exact = true });
        await name.FillAsync(Draft);

        await OpenDrawerAndSubmit(changing, "Register worker", "Register a worker", "Register worker", ("Name", "Nell"), ("First day", "2026-01-05"));
        await Expect(Link(changing, "Nell")).ToBeVisibleAsync();
        await Expect(Link(watching, "Nell")).ToBeVisibleAsync();
        await Expect(watching.GetByText("Records you can read: 1")).ToBeVisibleAsync();
        await Expect(name).ToHaveValueAsync(Draft);
        await Expect(name).ToBeFocusedAsync();
        // The link belongs to the new list, and still loads a whole document.
        await watching.Keyboard.PressAsync("Escape");
        await Link(watching, "Nell").ClickAsync();
        await Expect(watching).ToHaveURLAsync(new Regex("/workers/[0-9a-f]{32}$"));
    }

    /// <summary>A patch would otherwise remove the attribute that keeps a dialog open.</summary>
    [Fact]
    public async Task AnOpenConfirmationStaysOpenWhileTheListChanges()
    {
        var (watching, changing) = await OpenMembers("Aspen");
        await watching.Keyboard.PressAsync("Escape");
        await ChangeGrant(changing);
        await Grants(watching).First.ClickAsync();
        var confirmation = watching.GetByRole(AriaRole.Alertdialog);
        await Expect(confirmation).ToBeVisibleAsync();
        await ChangeGrant(changing);
        await Expect(watching.Locator("#member-list").GetByText(Roles[1])).ToBeVisibleAsync();
        await Expect(confirmation).ToBeVisibleAsync();
        await confirmation.GetByRole(AriaRole.Button, new() { Name = "Revoke", Exact = true }).ClickAsync();
        await Expect(confirmation).ToBeHiddenAsync();
        await Expect(Grants(watching)).ToHaveCountAsync(1);
    }

    /// <summary>The form offers only the members in the list, so a search has to change both.</summary>
    [Fact]
    public async Task ASearchOfTheMembersChangesWhomTheFormOffers()
    {
        var (watching, changing) = await OpenMembers("Linden");
        await watching.Keyboard.PressAsync("Escape");
        var search = watching.GetByRole(AriaRole.Searchbox, new() { Name = "Search members", Exact = true });
        await search.FillAsync("nobody");
        await Expect(watching.GetByText("No members match \"nobody\".")).ToBeVisibleAsync();
        await search.FillAsync("ben");
        await GrantToBen(watching, Roles[0]);
        await Expect(Grants(watching)).ToHaveCountAsync(1);
        // The form keeps to the search after a grant, and the page still follows changes from elsewhere.
        changes++;
        await ChangeGrant(changing);
        await Expect(Grants(watching)).ToHaveCountAsync(2, Soon);
        await Expect(watching.GetByText("Reload the page before you grant access.")).ToBeHiddenAsync();
        await GrantToBen(watching, Roles[2]);
        await Expect(Grants(watching)).ToHaveCountAsync(3);
    }

    /// <summary>The members form offered only Ben, so a new unit makes it out of date.</summary>
    [Fact]
    public async Task AFormSaysWhenItsChoicesHaveChanged()
    {
        var (watching, changing) = await OpenMembers("Cherry");
        await watching.Keyboard.PressAsync("Escape");
        await watching.GetByRole(AriaRole.Button, new() { Name = "Grant access", Exact = true }).ClickAsync();
        var outdated = watching.GetByText("Reload the page before you grant access.");
        await Expect(outdated).ToBeHiddenAsync();
        await Link(changing, "Overview").ClickAsync();
        await OpenDrawerAndSubmit(changing, "Add unit", "Add a unit", "Add unit", ("Unit name", "North"));
        await Expect(outdated).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ASearchStaysCurrentAndKeepsItsFilter()
    {
        var changing = await platform.NewPersonAsync();
        await Register(platform, changing, "Harbour", "Ada");
        var path = await Provision(changing, "Maple");
        await OpenDrawerAndSubmit(changing, "Add employer", "Add an employer", "Add employer");
        await Expect(changing.Locator(".employer")).ToHaveCountAsync(1);
        await changing.GotoAsync(new Uri(platform.Proxy, path + "/workers").ToString());
        var form = Form(changing, "Register a worker");
        async Task RegisterWorker(string name)
        {
            await OpenDrawerAndSubmit(changing, "Register worker", "Register a worker", "Register worker", ("Name", name), ("First day", "2026-01-05"));
            await Expect(form).ToBeHiddenAsync();
        }
        await RegisterWorker("Nell");
        await Expect(Link(changing, "Nell")).ToBeVisibleAsync();

        var watching = await changing.Context.NewPageAsync();
        await watching.GotoAsync(changing.Url);
        await Expect(Link(watching, "Nell")).ToBeVisibleAsync();
        var search = watching.GetByLabel("Search workers").GetByRole(AriaRole.Searchbox);
        await search.PressSequentiallyAsync("Sol");
        await Expect(watching.GetByText("No workers match")).ToBeVisibleAsync();

        // A saved form is empty again, so the next worker doesn't start with the last one's details.
        await changing.GetByRole(AriaRole.Button, new() { Name = "Register worker", Exact = true }).First.ClickAsync();
        await Expect(form.GetByLabel("Name", new() { Exact = true })).ToHaveValueAsync("");
        await Expect(form.GetByLabel("First day", new() { Exact = true })).ToHaveValueAsync("");
        await changing.Keyboard.PressAsync("Escape");
        await Expect(form).ToBeHiddenAsync();
        await RegisterWorker("Nora");
        await Expect(Link(changing, "Nora")).ToBeVisibleAsync();
        await RegisterWorker("Sol");
        await Expect(Link(watching, "Sol")).ToBeVisibleAsync();
        await Expect(watching.GetByText("Records you can read: 1")).ToBeVisibleAsync();
        await Expect(Link(watching, "Nell")).ToHaveCountAsync(0);
        await Expect(search).ToHaveValueAsync("Sol");

        await search.FillAsync("");
        await Expect(watching.GetByText("Records you can read: 3")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task AHiddenTabHoldsNoStreamAndCatchesUpWhenItIsShown()
    {
        var (watching, changing) = await OpenMembers("Rowan");
        await ChangeReaches(watching, changing);

        var closed = new TaskCompletionSource();
        watching.RequestFailed += (_, request) => { if (IsStream(request)) closed.TrySetResult(); };
        await Hide(watching, true);
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        changes++;
        await GrantToBen(changing, Roles[2]);
        await Expect(Grants(changing)).ToHaveCountAsync(changes);
        await Task.Delay(1500, TestContext.Current.CancellationToken);
        await Expect(Grants(watching)).ToHaveCountAsync(changes - 1);

        await Hide(watching, false);
        await Expect(Grants(watching)).ToHaveCountAsync(changes);
    }

    [Fact]
    public async Task AnEndedSessionLeavesASignInLinkAndTheDraftAndNoMoreRequests()
    {
        var (watching, changing) = await OpenMembers("Alder");
        await OpenAccountMenu(changing);
        await Submit(changing, "Sign out", "Sign out");
        await Expect(changing.Locator(".dc-account-name")).ToHaveCountAsync(0);

        // The next connection notices, which without this comes within five minutes.
        var answers = new List<int>();
        watching.Response += (_, response) => answers.Add(response.Status);
        await Hide(watching, true);
        await Hide(watching, false);
        await Expect(watching.GetByText("Your session has ended")).ToBeVisibleAsync();
        await Expect(Link(watching, "Sign in again")).ToBeVisibleAsync();
        await Task.Delay(4000, TestContext.Current.CancellationToken);
        // The patch removes the element that owns the stream, and then the stream ends. When the browser handles the end first,
        // it asks once more, and the answer without content is the last one. Otherwise it never asks again.
        Assert.True(answers is [200] or [200, 204], $"The browser went on asking: {string.Join(", ", answers)}.");
        await Expect(watching.GetByLabel("Name of the person to invite")).ToHaveValueAsync(Draft);
    }

    private static bool IsStream(IRequest request) => new Uri(request.Url).AbsolutePath.EndsWith("/members/live", StringComparison.Ordinal);

    /// <summary>Playwright keeps every tab visible, so the page is told that it was hidden or shown.</summary>
    private static Task Hide(IPage page, bool hidden) => page.EvaluateAsync("""
        hidden => {
            Object.defineProperty(document, 'hidden', { configurable: true, get: () => hidden });
            document.dispatchEvent(new Event('visibilitychange'));
        }
        """, hidden);
}
