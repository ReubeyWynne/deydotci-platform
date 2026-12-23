using System.Net.Http.Headers;
using System.Net.ServerSentEvents;
using System.Threading.Channels;
using Deydotci.Web.SignIn;

namespace Deydotci.Web.Live;

/// <summary>
/// Receives which areas of which organisations changed, through one connection for the whole host, and marks the viewers
/// that watch them. The API sends no data here. Each viewer reads again with its own token.
/// </summary>
internal sealed class Changes(IHttpClientFactory clients, IdentityClient identity, ILogger<Changes> log) : BackgroundService
{
    public const string Client = "signals";

    /// <summary>The API sends something every 15 seconds, so a longer silence means a broken connection.</summary>
    private static readonly TimeSpan LongestSilence = TimeSpan.FromSeconds(45), LongestStart = TimeSpan.FromSeconds(10);

    /// <summary>When every viewer must read again, their reads are spread over this time.</summary>
    private static readonly TimeSpan Spread = TimeSpan.FromSeconds(1);

    private readonly Lock gate = new();
    // An address accepts the ID of an organisation in either case.
    private readonly Dictionary<string, HashSet<Viewer>> viewers = new(StringComparer.OrdinalIgnoreCase);

    public Viewer Watch(string organisation, IReadOnlyCollection<string> areas)
    {
        var viewer = new Viewer(this, organisation, areas);
        lock (gate)
        {
            if (!viewers.TryGetValue(organisation, out var watching)) viewers[organisation] = watching = [];
            watching.Add(viewer);
        }
        return viewer;
    }

    /// <summary>How many live pages this host serves.</summary>
    public int Count { get { lock (gate) return viewers.Values.Sum(watching => watching.Count); } }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        var warned = false;
        while (true)
        {
            var received = false;
            try
            {
                await ReceiveAsync(() => received = true, stopping);
            }
            catch (Exception ex) when (!stopping.IsCancellationRequested)
            {
                // Live pages still read again whenever they reconnect, so they fall behind by minutes at most. One warning
                // covers an outage, however many attempts it takes.
                if (received || !warned) log.LogWarning(ex, "This host doesn't receive change signals. It tries until it does.");
                warned = true;
            }
            await Task.Delay(Random.Shared.Next(200, 1000), stopping);
        }
    }

    private async Task ReceiveAsync(Action received, CancellationToken stopping)
    {
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        silence.CancelAfter(LongestStart);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/signals");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await identity.SignalsTokenAsync(silence.Token));
        using var client = clients.CreateClient(Client);
        using var answer = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, silence.Token);
        answer.EnsureSuccessStatusCode();
        await foreach (var signal in SseParser.Create(await answer.Content.ReadAsStreamAsync(silence.Token)).EnumerateAsync(silence.Token))
        {
            silence.CancelAfter(LongestSilence);
            received();
            Mark(signal);
        }
    }

    private void Mark(SseItem<string> signal)
    {
        switch (signal.EventType)
        {
            case "everything":
                Viewer[] all;
                lock (gate) all = [.. viewers.Values.SelectMany(watching => watching)];
                foreach (var viewer in all) _ = viewer.MarkWithinAsync(Spread);
                break;
            case "changed" when signal.Data.Split(' ') is [var organisation, var areas]:
                lock (gate)
                {
                    if (!viewers.TryGetValue(organisation, out var watching)) return;
                    var changed = areas.Split(',');
                    foreach (var viewer in watching) if (viewer.Areas.Any(changed.Contains)) viewer.Mark();
                }
                break;
        }
    }

    private void Forget(Viewer viewer)
    {
        lock (gate)
            if (viewers.TryGetValue(viewer.Organisation, out var watching) && watching.Remove(viewer) && watching.Count == 0) viewers.Remove(viewer.Organisation);
    }

    /// <summary>One live page. It keeps a mark and not a queue, so any number of changes during a read cost one more read.</summary>
    internal sealed class Viewer(Changes changes, string organisation, IReadOnlyCollection<string> areas) : IDisposable
    {
        private readonly Channel<bool> mark = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

        public string Organisation => organisation;

        public IReadOnlyCollection<string> Areas => areas;

        public void Mark() => mark.Writer.TryWrite(true);

        public async Task MarkWithinAsync(TimeSpan spread)
        {
            await Task.Delay(spread * Random.Shared.NextDouble());
            Mark();
        }

        /// <summary>Waits until something may have changed.</summary>
        public ValueTask<bool> MarkedAsync(CancellationToken cancellation) => mark.Reader.ReadAsync(cancellation);

        public void Dispose() => changes.Forget(this);
    }
}

/// <summary>The areas that the API names in its signals.</summary>
internal static class Areas
{
    public const string Access = "Access", Organisation = "Organisation", Workforce = "Workforce", Audit = "Audit", Attendance = "Attendance";
}
