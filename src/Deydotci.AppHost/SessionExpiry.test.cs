using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Playwright;
using Xunit;
using static Deydotci.AppHost.BrowserJourneys;
using static Microsoft.Playwright.Assertions;

namespace Deydotci.AppHost;

/// <summary>
/// What a person sees when their session ends on an open Hyper page. The page is <c>Deydotci.Web/Lab/SessionLab.cs</c>.
/// </summary>
[Collection(BrowserTests.Name)]
[Trait("Category", "slow")]
public sealed class SessionExpiry(PlatformFixture platform) : IAsyncLifetime
{
    private const string Plain = "/lab/session?keepDraft=false", WithDraft = "/lab/session?keepDraft=true";

    /// <summary>Long enough for a retry that Datastar makes after one second, and for the one that follows two seconds later.</summary>
    private static readonly TimeSpan TwoRetries = TimeSpan.FromSeconds(4);

    private readonly List<string> requests = [];

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (TestContext.Current.TestState?.Result == TestResult.Failed) await platform.SaveEvidenceAsync(TestContext.Current.TestMethod!.MethodName);
        await platform.ClosePeopleAsync();
    }

    private static ILocator Notice(IPage page) => page.GetByText("Your session has ended.");

    private int Sent(string method, string path) => requests.Count(request => request.StartsWith($"{method} {path}", StringComparison.Ordinal));

    /// <summary>Opens the page with an unsaved note, and returns after the session has ended.</summary>
    private async Task<(IPage Page, string Account)> OpenUntilTheSessionEnds(string url)
    {
        var page = await platform.NewPersonAsync();
        var account = await Register(platform, page, "Harbour", "Ada");
        await Expect(page.Locator(".dc-account-name")).ToBeVisibleAsync();
        await page.GotoAsync(url);
        await Submit(page, "End the session", "End it in 4 seconds");
        await Expect(page.Locator("#lab-tick")).ToHaveTextAsync(new Regex("Tick [1-9]"));
        await page.GetByLabel("Note").FillAsync("Unsaved words");
        await Task.Delay(TimeSpan.FromSeconds(4.5), TestContext.Current.CancellationToken);
        page.Request += (_, request) => requests.Add($"{request.Method} {new Uri(request.Url).AbsolutePath}");
        return (page, account);
    }

    /// <summary>Signs in through the provider's login page, as on a new day, and waits for the page that the person left.</summary>
    private static async Task SignInAgain(IPage page, string account, string returnsTo)
    {
        await FindProvider(page, "Harbour");
        await LogIn(page, "harbour", account);
        await Expect(page).ToHaveURLAsync(new Regex(Regex.Escape(returnsTo) + "$"));
    }

    /// <summary>Ends the sessions at the identity host and the provider too. The pages' own cookie stays, and has expired.</summary>
    private static Task ForgetOtherSessions(IPage page) => page.Context.ClearCookiesAsync(new() { NameRegex = new Regex("^(?!deydotci(C[0-9]+)?$)") });

    private static Task HideAndShow(IPage page) => page.EvaluateAsync("""
        () => {
            for (const hidden of [true, false]) {
                Object.defineProperty(document, 'hidden', { configurable: true, get: () => hidden });
                document.dispatchEvent(new Event('visibilitychange'));
            }
        }
        """);

    [Fact]
    public async Task ACommandIsSentOnceAndLeadsToSignInAndBackToTheSameUrl()
    {
        var (ada, account) = await OpenUntilTheSessionEnds(WithDraft);
        await ForgetOtherSessions(ada);
        await ada.GetByRole(AriaRole.Button, new() { Name = "Save note" }).ClickAsync();
        await SignInAgain(ada, account, WithDraft);
        await Expect(ada.GetByText("Nothing saved")).ToBeVisibleAsync();
        Assert.Equal(1, Sent("POST", "/lab/session/note"));
        // The browser stored the note, so it is still there and can be saved now.
        await Expect(ada.GetByLabel("Note")).ToHaveValueAsync("Unsaved words");
        await ada.GetByRole(AriaRole.Button, new() { Name = "Save note" }).ClickAsync();
        await Expect(ada.GetByText("Saved: Unsaved words")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task ACommandAsksBeforeTheSignInDiscardsAnUnsavedNote()
    {
        var (ada, account) = await OpenUntilTheSessionEnds(Plain);
        await ForgetOtherSessions(ada);
        var (questions, leave) = (new List<string>(), false);
        ada.Dialog += async (_, dialog) =>
        {
            questions.Add(dialog.Message);
            await (leave ? dialog.AcceptAsync() : dialog.DismissAsync());
        };
        var save = ada.GetByRole(AriaRole.Button, new() { Name = "Save note" });
        await ada.RunAndWaitForResponseAsync(() => save.ClickAsync(), "**/lab/session/note");
        await Expect(ada.GetByLabel("Note")).ToHaveValueAsync("Unsaved words");
        await Task.Delay(TwoRetries, TestContext.Current.CancellationToken);
        Assert.Equal(1, Sent("POST", "/lab/session/note"));
        Assert.Contains("discards your unsaved note", Assert.Single(questions), StringComparison.Ordinal);

        leave = true;
        await save.ClickAsync();
        await SignInAgain(ada, account, Plain);
    }

    [Fact]
    public async Task ALiveStreamEndsWithALinkToSignInAndDoesNotReconnect()
    {
        var (ada, account) = await OpenUntilTheSessionEnds(Plain);
        await Expect(Notice(ada)).ToBeVisibleAsync();
        await Expect(ada.GetByLabel("Note")).ToHaveValueAsync("Unsaved words");
        var last = await ada.Locator("#lab-tick").InnerTextAsync();
        await HideAndShow(ada);
        await Task.Delay(TwoRetries, TestContext.Current.CancellationToken);
        await Expect(ada.Locator("#lab-tick")).ToHaveTextAsync(last);
        // Showing the tab again can ask once more, and the answer without content ends that.
        Assert.InRange(Sent("GET", "/lab/session/live"), 0, 1);

        await ForgetOtherSessions(ada);
        await Link(ada, "Sign in again").ClickAsync();
        await SignInAgain(ada, account, Plain);
        await Expect(Notice(ada)).ToHaveCountAsync(0);
    }
}
