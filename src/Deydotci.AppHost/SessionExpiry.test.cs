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
/// The explicit tests state what hyperwidgets issue 227 asks for and fail today, so they run only on request:
/// <c>dotnet inlay test --project Deydotci.AppHost -- --explicit only</c>.
/// </summary>
[Collection(BrowserTests.Name)]
[Trait("Category", "slow")]
public sealed class SessionExpiry(PlatformFixture platform) : IAsyncLifetime
{
    private const string Handled = "/lab/session?handled=true&keepDraft=false", HandledWithDraft = "/lab/session?handled=true&keepDraft=true",
        AuthorizeOnly = "/lab/session?handled=false&keepDraft=false";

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
    public async Task ACommandLeadsToSignInAndBackToTheSameUrl()
    {
        var (ada, account) = await OpenUntilTheSessionEnds(Handled);
        await ForgetOtherSessions(ada);
        var answer = await ada.RunAndWaitForResponseAsync(() => ada.GetByRole(AriaRole.Button, new() { Name = "Save note" }).ClickAsync(), "**/lab/session/note/**");
        Assert.Equal(200, answer.Status);
        await SignInAgain(ada, account, Handled);
        await Expect(ada.GetByText("Nothing saved")).ToBeVisibleAsync();
        Assert.Equal(1, Sent("POST", "/lab/session/note"));
    }

    [Fact]
    public async Task ALiveStreamEndsWithALinkToSignInAndDoesNotReconnect()
    {
        var (ada, account) = await OpenUntilTheSessionEnds(Handled);
        await Expect(Notice(ada)).ToBeVisibleAsync();
        await Expect(ada.GetByLabel("Note")).ToHaveValueAsync("Unsaved words");
        var last = await ada.Locator("#lab-tick").InnerTextAsync();
        await HideAndShow(ada);
        await Task.Delay(TwoRetries, TestContext.Current.CancellationToken);
        await Expect(ada.Locator("#lab-tick")).ToHaveTextAsync(last);
        Assert.Equal(0, Sent("GET", "/lab/session/live"));

        await ForgetOtherSessions(ada);
        await Link(ada, "Sign in again").ClickAsync();
        await SignInAgain(ada, account, Handled);
        await Expect(Notice(ada)).ToHaveCountAsync(0);
    }

    [Fact]
    public async Task ANoteThatTheBrowserStoresSurvivesSignIn()
    {
        var (ada, account) = await OpenUntilTheSessionEnds(HandledWithDraft);
        await ForgetOtherSessions(ada);
        await ada.GetByRole(AriaRole.Button, new() { Name = "Save note" }).ClickAsync();
        await SignInAgain(ada, account, HandledWithDraft);
        await Expect(ada.GetByLabel("Note")).ToHaveValueAsync("Unsaved words");
        await ada.GetByRole(AriaRole.Button, new() { Name = "Save note" }).ClickAsync();
        await Expect(ada.GetByText("Saved: Unsaved words")).ToBeVisibleAsync();
    }

    /// <summary>Fails until hyperwidgets issue 239 is fixed.</summary>
    [Fact(Explicit = true)]
    public async Task WithAuthorizeAloneACommandLeadsToSignIn()
    {
        var (ada, account) = await OpenUntilTheSessionEnds(AuthorizeOnly);
        await ForgetOtherSessions(ada);
        await ada.GetByRole(AriaRole.Button, new() { Name = "Save note" }).ClickAsync();
        await SignInAgain(ada, account, AuthorizeOnly);
    }

    /// <summary>Fails until hyperwidgets issue 240 is fixed.</summary>
    [Fact(Explicit = true)]
    public async Task WithAuthorizeAloneACommandIsSentOnce()
    {
        var (ada, _) = await OpenUntilTheSessionEnds(AuthorizeOnly);
        await ada.GetByRole(AriaRole.Button, new() { Name = "Save note" }).ClickAsync();
        await Task.Delay(TwoRetries, TestContext.Current.CancellationToken);
        Assert.Equal(1, Sent("POST", "/lab/session/note"));
    }

    /// <summary>Fails until hyperwidgets issue 241 is fixed.</summary>
    [Fact(Explicit = true)]
    public async Task WithAuthorizeAloneALiveStreamEnds()
    {
        var (ada, _) = await OpenUntilTheSessionEnds(AuthorizeOnly);
        var last = await ada.Locator("#lab-tick").InnerTextAsync();
        await Task.Delay(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
        await Expect(ada.Locator("#lab-tick")).ToHaveTextAsync(last);
    }

    /// <summary>Fails until hyperwidgets issue 241 is fixed.</summary>
    [Fact(Explicit = true)]
    public async Task WithAuthorizeAloneALiveStreamDoesNotReconnectInALoop()
    {
        var (ada, _) = await OpenUntilTheSessionEnds(AuthorizeOnly);
        await HideAndShow(ada);
        await Task.Delay(TwoRetries, TestContext.Current.CancellationToken);
        Assert.InRange(Sent("GET", "/lab/session/live"), 0, 1);
    }

    /// <summary>Fails until hyperwidgets issue 242 is fixed.</summary>
    [Fact(Explicit = true)]
    public async Task AnUnsavedNoteSurvivesSignIn()
    {
        var (ada, account) = await OpenUntilTheSessionEnds(Handled);
        await ForgetOtherSessions(ada);
        await ada.GetByRole(AriaRole.Button, new() { Name = "Save note" }).ClickAsync();
        await SignInAgain(ada, account, Handled);
        await Expect(ada.GetByLabel("Note")).ToHaveValueAsync("Unsaved words");
    }
}
