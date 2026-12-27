using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.ServerSentEvents;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Xunit;

namespace Deydotci.Platform.Signals;

/// <summary>
/// An open page with its live stream, as Datastar runs it: it applies each patch by ID, opens the stream again after every
/// end, states the last ID that it saw, and stops only when an answer has no content.
/// </summary>
internal sealed class LiveTab : IAsyncDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private readonly CancellationTokenSource closed = new();
    private readonly HttpClient client;
    private readonly IHtmlDocument page;
    private readonly Task following;
    private readonly Lock gate = new();
    private CancellationTokenSource connection = new();
    private SseParser<string>? events;
    private string? lastId;
    private string? offer;

    private LiveTab(HttpClient client, IHtmlDocument page)
    {
        (this.client, this.page) = (client, page);
        following = Task.Run(FollowAsync);
    }

    /// <summary>How often the stream was opened, and how many patches came after the first one, which repeats the page.</summary>
    public int Connections { get; private set; }

    public int Patches { get; private set; }

    /// <summary>Whether the page has stopped asking for updates.</summary>
    public bool Ended => following.IsCompleted;

    /// <summary>Whether the browser would say that the page's form is out of date. The form and each patch state an offer.</summary>
    public bool FormIsOutdated { get { lock (gate) return offer is not null && offer != OfferIn(page.QuerySelector("[data-signals\\:_offer]")!.GetAttribute("data-signals:_offer")!); } }

    private static string OfferIn(string signals) => Regex.Match(signals, "\"fingerprint\":\"([0-9a-f]+)\"").Groups[1].Value;

    public string Text { get { lock (gate) return page.Body!.TextContent; } }

    public static async Task<LiveTab> OpenAsync(Browser browser, Func<HttpMessageHandler> pages, string path)
    {
        var client = browser.NewTab(pages);
        client.Timeout = Timeout.InfiniteTimeSpan;
        using var answer = await client.GetAsync(path, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var tab = new LiveTab(client, await Browser.Read(answer));
        // The first answer is one event for each part of the page, and its ID comes last.
        await tab.Until(() => tab.LastId is not (null or "new"), "the stream sent its whole first answer");
        tab.Patches = 0;
        return tab;
    }

    /// <summary>The parser reads an event with an ID and no data without returning it, as a browser does.</summary>
    private string? LastId => events?.LastEventId is { Length: > 0 } id ? id : lastId;

    private string? Stream { get { lock (gate) return page.QuerySelector("[data-init*='@get(']")?.GetAttribute("data-init") is { } init
        ? Regex.Unescape(Regex.Match(init, "@get\\([\"']([^\"']+)[\"']").Groups[1].Value) : null; } }

    private async Task FollowAsync()
    {
        var address = Stream ?? throw new InvalidOperationException("The page has no live stream.");
        while (!closed.IsCancellationRequested)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, address);
                if ((lastId = LastId) is not null) request.Headers.Add("Last-Event-ID", lastId);
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(closed.Token, connection.Token);
                using var answer = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stop.Token);
                if (answer.StatusCode == HttpStatusCode.NoContent) return;
                answer.EnsureSuccessStatusCode();
                Connections++;
                events = SseParser.Create(await answer.Content.ReadAsStreamAsync(stop.Token));
                await foreach (var patch in events.EnumerateAsync(stop.Token))
                    Apply(patch.Data);
            }
            catch (Exception ex) when (ex is HttpRequestException or System.IO.IOException or OperationCanceledException or ObjectDisposedException) { }
            if (connection.IsCancellationRequested) connection = new();
            try { await Task.Delay(100, closed.Token); } catch (OperationCanceledException) { }
        }
    }

    private void Apply(string data)
    {
        if (data.StartsWith("signals ") && data.Contains("_offer")) lock (gate) offer = OfferIn(data);
        var html = string.Join('\n', data.Split('\n').Where(line => line.StartsWith("elements ")).Select(line => line["elements ".Length..]));
        if (html.Length == 0) return;
        lock (gate)
        {
            var fragment = new HtmlParser().ParseDocument(html);
            foreach (var element in fragment.Body!.Children.ToArray())
                (page.GetElementById(element.Id!) ?? throw new InvalidOperationException($"No element #{element.Id}.")).Replace(page.Import(element));
            Patches++;
        }
    }

    /// <summary>Breaks the connection, as a network does. The page opens it again.</summary>
    public void Drop() => connection.Cancel();

    public Task Shows(string text) => Until(() => Text.Contains(text), $"the page showed \"{text}\"");

    public Task Hides(string text) => Until(() => !Text.Contains(text), $"the page hid \"{text}\"");

    public async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Limit;
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, $"Waited too long until {what}. {Connections} connections, {Patches} patches. The page says: {Regex.Replace(Text, "\\s+", " ")}");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    public async ValueTask DisposeAsync()
    {
        await closed.CancelAsync();
        await following;
        client.Dispose();
        closed.Dispose();
    }
}
