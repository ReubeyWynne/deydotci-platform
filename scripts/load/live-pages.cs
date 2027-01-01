#!/usr/bin/env dotnet
#:package AngleSharp@1.11.3
#:property PublishAot=false
// Measures live pages under load, against the setup that setup.sh starts:
//   taskset -c 3 dotnet run -c Release scripts/load/live-pages.cs -- delay
//   delay   1,000 open pages in 50 organisations. How long does a change take to reach each page, and what does a page cost?
//   crash   the same pages. One copy of the pages crashes, and later one of the API. How long until every page is current?
//   crowd   200 open pages of one organisation that changes all the time. How much slower do other people's page loads get?
// Each open page reads its stream as Datastar does: it connects again after every end, with the last ID that it saw.
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.ServerSentEvents;
using System.Text.RegularExpressions;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

var work = Environment.GetEnvironmentVariable("WORK") ?? Path.Combine(Path.GetTempPath(), "deydotci-load");
var setup = Environment.GetEnvironmentVariable("SETUP") ?? "scripts/load/setup.sh";
var options = args.Skip(1).Select(option => option.TrimStart('-').Split('=')).ToDictionary(pair => pair[0], pair => pair[1]);
int Option(string name, int otherwise) => options.TryGetValue(name, out var value) ? int.Parse(value, CultureInfo.InvariantCulture) : otherwise;
string[] hosts = ["web", "web-2", "platform", "platform-2", "identity"];

await (args.FirstOrDefault() switch { "delay" => Delay(), "crash" => Crash(), "crowd" => Crowd(), _ => throw new ArgumentException("Choose delay, crash or crowd.") });

async Task Delay()
{
    var organisations = await Populate(Option("organisations", 50), Option("members", 5));
    var before = hosts.ToDictionary(host => host, Memory);
    var tabs = await Open(organisations, Option("tabs", 20));
    await Task.Delay(TimeSpan.FromSeconds(5));
    foreach (var host in hosts.Take(2)) Console.WriteLine($"{host}: {Memory(host) - before[host]:N0} KB more for {tabs.Count / 2} open pages, {(Memory(host) - before[host]) / (tabs.Count / 2.0):N0} KB each");

    var usage = new Usage(work, hosts);
    var length = TimeSpan.FromSeconds(Option("seconds", 60));
    await ChangeAll(organisations, length, perSecond: Option("changes", 5));
    usage.Report();
    await Settle(organisations, tabs);
    Report("Delay from the command to the patch", organisations.SelectMany(organisation => organisation.Delays));
    Console.WriteLine($"{tabs.Sum(tab => tab.Connections) - tabs.Count} streams ended and started again. {organisations.Sum(organisation => organisation.Commands)} changes, {tabs.Sum(tab => tab.Patches)} patches.");
    foreach (var host in hosts) Console.WriteLine($"{host}: {Memory(host) / 1024:N0} MB");
}

async Task Crash()
{
    var organisations = await Populate(Option("organisations", 50), Option("members", 5));
    var tabs = await Open(organisations, Option("tabs", 20));
    foreach (var (action, host) in new[] { ("", ""), ("kill", "web-2"), ("kill", "platform-2"), ("stop", "web-2"), ("stop", "platform-2") })
    {
        // Half of the pages follow each copy again, as if they had all renewed their tokens since the last round.
        foreach (var tab in tabs) tab.Reconnect();
        await Task.Delay(TimeSpan.FromSeconds(4));
        await Settle(organisations, tabs);
        var connections = tabs.Sum(tab => tab.Connections);
        foreach (var organisation in organisations) organisation.Delays.Clear();
        // The first round stops nothing, so it shows what the changes alone cost.
        var stopping = action == "" ? Task.CompletedTask : Setup(action, host);
        if (action == "kill") await stopping;
        // Every organisation changes at once, just after the copy has stopped, so every page has something to catch up with.
        var clock = Stopwatch.StartNew();
        await Task.WhenAll(organisations.Select(organisation => organisation.ChangeAsync()));
        await stopping;
        await Settle(organisations, tabs);
        Report(action == "" ? "A change for every page at once" : $"{action} {host}, then a change for every page at once", organisations.SelectMany(organisation => organisation.Delays));
        Console.WriteLine($"  {tabs.Sum(tab => tab.Connections) - connections} streams started again.");
        if (action != "") await Setup("start", host);
        await Task.Delay(TimeSpan.FromSeconds(3));
    }
}

async Task Crowd()
{
    var crowd = (await Populate(1, Option("members", 20)))[0];
    var others = await Populate(8, Option("members", 20));
    await Loads(others, TimeSpan.FromSeconds(10));
    var tabs = await Open([crowd], Option("tabs", 200));
    for (var round = 1; round <= Option("rounds", 3); round++)
    {
        Report($"Round {round}: page loads while the crowd's data is still", await Loads(others, TimeSpan.FromSeconds(15)));
        var usage = new Usage(work, hosts);
        var patches = tabs.Sum(tab => tab.Patches);
        using var stop = new CancellationTokenSource();
        var changing = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                await crowd.ChangeAsync();
                await Task.Delay(TimeSpan.FromMilliseconds(Option("every", 1000)));
            }
        });
        Report($"Round {round}: page loads while the crowd's data changes", await Loads(others, TimeSpan.FromSeconds(15)));
        stop.Cancel();
        await changing;
        Console.WriteLine($"  {(tabs.Sum(tab => tab.Patches) - patches) / 15.0:N0} patches a second for {tabs.Count} pages.");
        usage.Report();
        await Settle([crowd], tabs);
    }

    // The loads start at fixed times, so a slow answer doesn't make the test gentler.
    async Task<List<double>> Loads(List<Organisation> from, TimeSpan length)
    {
        var times = new ConcurrentBag<double>();
        var running = new List<Task>();
        var clock = Stopwatch.StartNew();
        for (var i = 0; clock.Elapsed < length; i++)
        {
            var organisation = from[i % from.Count];
            running.Add(Task.Run(async () =>
            {
                var began = Stopwatch.GetTimestamp();
                (await organisation.Admin.GetAsync(organisation.Members)).Dispose();
                times.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            }));
            var next = TimeSpan.FromSeconds((i + 1) / (double)Option("loads", 20)) - clock.Elapsed;
            if (next > TimeSpan.Zero) await Task.Delay(next);
        }
        await Task.WhenAll(running);
        return [.. times];
    }
}

// ---- Setup

async Task<List<Organisation>> Populate(int count, int members)
{
    var made = new ConcurrentBag<Organisation>();
    // The first organisation of a new database creates the tables. Marten can miss a second one that arrives meanwhile.
    await AddAsync();
    await Parallel.ForEachAsync(Enumerable.Range(1, count - 1), new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (_, _) => await AddAsync());
    return [.. made];

    async Task AddAsync()
    {
        var run = Guid.NewGuid().ToString("N")[..6];
        var admin = new Person();
        await admin.SignUpAsync($"Admin {run}");
        using var home = await admin.GetAsync("/");
        using var asked = await admin.SubmitAsync(await Person.ReadAsync(home), "Provision a root organisation", new() { ["name"] = $"Load {run}" });
        var path = await admin.OpenedAsync(asked);
        for (var member = 1; member < members; member++)
        {
            using var page = await admin.GetAsync(path + "/members");
            using var issued = await admin.SubmitAsync(await Person.ReadAsync(page), "Invite a member", new() { ["name"] = $"Member {member}" });
            var invitation = new Uri((await Person.ReadAsync(issued)).QuerySelector(".invitation-link")!.TextContent).AbsolutePath;
            var joining = new Person();
            await joining.SignUpAsync($"Member {member} {run}");
            await joining.OpenedAsync(await joining.PostAsync(invitation + "/accept", []));
        }
        made.Add(await Organisation.OpenAsync(admin, path));
    }
}

async Task<List<Tab>> Open(List<Organisation> organisations, int each)
{
    var tabs = new ConcurrentBag<Tab>();
    await Parallel.ForEachAsync(organisations.SelectMany(organisation => Enumerable.Range(0, each).Select(number => (organisation, number))), new ParallelOptions { MaxDegreeOfParallelism = 16 },
        async (tab, _) => tabs.Add(await Tab.OpenAsync(tab.organisation, tab.number)));
    foreach (var organisation in organisations) organisation.Tabs = [.. tabs.Where(tab => tab.Organisation == organisation)];
    while (tabs.Any(tab => tab.Connections == 0)) await Task.Delay(50);
    Console.WriteLine($"{tabs.Count} pages are open.");
    return [.. tabs];
}

async Task ChangeAll(List<Organisation> organisations, TimeSpan length, double perSecond)
{
    var running = new List<Task>();
    var clock = Stopwatch.StartNew();
    for (var i = 0; clock.Elapsed < length; i++)
    {
        running.Add(organisations[i % organisations.Count].ChangeAsync());
        var next = TimeSpan.FromSeconds((i + 1) / perSecond) - clock.Elapsed;
        if (next > TimeSpan.Zero) await Task.Delay(next);
    }
    await Task.WhenAll(running);
}

// Waits until every page shows the last change of its organisation, and fails when one never does.
async Task Settle(List<Organisation> organisations, List<Tab> tabs)
{
    var clock = Stopwatch.StartNew();
    while (tabs.Count(tab => !tab.Current) is > 0 and var behind)
    {
        if (clock.Elapsed > TimeSpan.FromSeconds(60)) { Console.WriteLine($"{behind} PAGES NEVER SHOWED THE NEWEST STATE"); return; }
        await Task.Delay(50);
    }
    Console.WriteLine($"All {tabs.Count} pages show the newest state.");
}

async Task Setup(string action, string host)
{
    using var process = Process.Start(new ProcessStartInfo("bash", [setup, action, host]))!;
    await process.WaitForExitAsync();
    if (process.ExitCode != 0) throw new InvalidOperationException($"setup.sh {action} {host} failed.");
}

long Memory(string host) => long.Parse(Regex.Match(File.ReadAllText($"/proc/{File.ReadAllText(Path.Combine(work, host + ".pid")).Trim()}/status"), @"VmRSS:\s+(\d+)").Groups[1].Value, CultureInfo.InvariantCulture);

static void Report(string what, IEnumerable<double> times)
{
    var sorted = times.Order().ToArray();
    double At(double share) => sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * share))];
    Console.WriteLine(sorted.Length == 0 ? $"{what}: nothing" : $"{what}: median {At(.5):N0} ms, 95th percentile {At(.95):N0} ms, longest {sorted[^1]:N0} ms ({sorted.Length} measured)");
}

/// <summary>A person with one browser, who has an account of their own.</summary>
internal sealed class Person
{
    private static readonly string[] Copies = ["https://localhost:5100", "https://localhost:5101"];

    private readonly HttpClient client = new(new SocketsHttpHandler
    {
        CookieContainer = new(), EnableMultipleHttp2Connections = true, UseProxy = false,
        SslOptions = new() { RemoteCertificateValidationCallback = (_, _, _, _) => true },
    })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    public static async Task<IHtmlDocument> ReadAsync(HttpResponseMessage answer) =>
        answer.IsSuccessStatusCode ? new HtmlParser().ParseDocument(await answer.Content.ReadAsStringAsync())
            : throw new InvalidOperationException($"{answer.RequestMessage!.RequestUri} answered {(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync()}");

    /// <summary>Asks one copy of the pages, and the other when nobody answers there, as a proxy would.</summary>
    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string address, int copy, Dictionary<string, string>? form = null, string? lastId = null, bool stream = false)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = new HttpRequestMessage(method, new Uri(new Uri(Copies[(copy + attempt) % Copies.Length]), address)) { Content = form is null ? null : new FormUrlEncodedContent(form), Version = HttpVersion.Version20 };
            if (method == HttpMethod.Post) request.Headers.Add("Origin", request.RequestUri!.GetLeftPart(UriPartial.Authority));
            if (lastId is not null) request.Headers.Add("Last-Event-ID", lastId);
            // Hyper answers a protected stream only to Datastar.
            if (stream) request.Headers.Add("Datastar-Request", "true");
            try { return await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead); }
            catch (HttpRequestException) when (attempt < 3) { }
        }
    }

    private static int turn;

    public async Task<HttpResponseMessage> GetAsync(string address)
    {
        var answer = await SendAsync(HttpMethod.Get, address, Interlocked.Increment(ref turn) & 1);
        await answer.Content.LoadIntoBufferAsync();
        return answer;
    }

    public Task<HttpResponseMessage> PostAsync(string address, Dictionary<string, string> fields, int copy = 0) =>
        SendAsync(HttpMethod.Post, address, copy, fields);

    public Task<HttpResponseMessage> SubmitAsync(IHtmlDocument page, string form, Dictionary<string, string> values, string? at = null)
    {
        var found = page.QuerySelectorAll("form").Single(candidate => candidate.GetAttribute("aria-label") == form);
        var fields = Fields(found);
        foreach (var (name, value) in values) fields[name] = value;
        return PostAsync(at is null ? found.GetAttribute("action")! : new Uri(new Uri(at), found.GetAttribute("action")!).ToString(), fields);
    }

    public static Dictionary<string, string> Fields(AngleSharp.Dom.IElement form) => form.QuerySelectorAll("input[name], select[name]").ToDictionary(
        field => field.GetAttribute("name")!, field => field is IHtmlSelectElement select ? select.Options.FirstOrDefault()?.Value ?? "" : field.GetAttribute("value") ?? "");

    public async Task SignUpAsync(string name)
    {
        // Providers return people to the first copy.
        using var chooser = await SendAsync(HttpMethod.Get, "/sign-in", 0);
        var address = chooser.RequestMessage!.RequestUri!.ToString();
        using var home = await SubmitAsync(await ReadAsync(chooser), "Sign in as a new person", new() { ["name"] = name }, address);
        home.EnsureSuccessStatusCode();
    }

    /// <summary>Follows a progress page until the organisation opens, and returns its path.</summary>
    public async Task<string> OpenedAsync(HttpResponseMessage answer)
    {
        for (var clock = Stopwatch.StartNew(); ; answer = await GetAsync(answer.RequestMessage!.RequestUri!.AbsolutePath))
        {
            await ReadAsync(answer);
            var path = answer.RequestMessage!.RequestUri!.AbsolutePath;
            if (path.StartsWith("/orgs/", StringComparison.Ordinal)) return path;
            if (clock.Elapsed > TimeSpan.FromSeconds(60)) throw new TimeoutException($"{path} never opened an organisation.");
            await Task.Delay(100);
        }
    }
}

/// <summary>An organisation whose administrator grants one member a role and revokes it again, in turn.</summary>
internal sealed class Organisation(Person admin, string path, Dictionary<string, string> grant)
{
    private readonly List<(string? Grant, long Began)> changes = [];

    public Person Admin => admin;

    public string Members => path + "/members";

    public Tab[] Tabs { get; set; } = [];

    public ConcurrentBag<double> Delays { get; } = [];

    /// <summary>How many changes have begun. An even number means that the last one revoked the grant.</summary>
    public int Commands { get { lock (changes) return changes.Count; } }

    public static async Task<Organisation> OpenAsync(Person admin, string path)
    {
        using var answer = await admin.GetAsync(path + "/members");
        var form = (await Person.ReadAsync(answer)).QuerySelectorAll("form").Single(candidate => candidate.GetAttribute("aria-label") == "Grant access");
        return new(admin, path, Person.Fields(form));
    }

    public async Task ChangeAsync()
    {
        string? granted;
        string id;
        lock (changes)
        {
            granted = changes.Count % 2 == 0 ? null : changes[^1].Grant;
            id = granted ?? Guid.CreateVersion7().ToString("N");
            changes.Add((granted is null ? id : null, Stopwatch.GetTimestamp()));
        }
        var fields = new Dictionary<string, string>(grant) { ["grant"] = id };
        for (var attempt = 0; ; attempt++)
        {
            using var answer = await admin.PostAsync(granted is null ? path + "/grants" : path + "/grants/revoke", granted is null ? fields : new() { ["member"] = grant["member"], ["grant"] = id }, changes.Count & 1);
            // A copy that crashed during a command leaves its result unknown. A repeated command then either succeeds or
            // answers that its work is done.
            if (answer.IsSuccessStatusCode || attempt > 0 && (await answer.Content.ReadAsStringAsync()).Contains("already", StringComparison.Ordinal)) return;
            if (attempt == 50) throw new InvalidOperationException($"The change answered {(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync()}");
            await Task.Delay(200);
        }
    }

    /// <summary>The number of changes that a list with this content includes.</summary>
    public int Seen(string list, int already)
    {
        lock (changes)
        {
            for (var count = changes.Count; count > already; count--)
                if (changes[count - 1].Grant is { } id ? list.Contains(id, StringComparison.Ordinal) : !list.Contains(changes[count - 2].Grant!, StringComparison.Ordinal))
                {
                    for (var change = already; change < count; change++) Delays.Add(Stopwatch.GetElapsedTime(changes[change].Began).TotalMilliseconds);
                    return count;
                }
            return already;
        }
    }
}

/// <summary>An open members page.</summary>
internal sealed partial class Tab(Organisation organisation, int number, string stream)
{
    private int seen;

    public Organisation Organisation => organisation;

    public int Connections { get; private set; }

    public int Patches { get; private set; }

    private CancellationTokenSource connection = new();

    /// <summary>Drops the stream. The page opens it again at its own copy.</summary>
    public void Reconnect() => connection.Cancel();

    public bool Current => seen == organisation.Commands;

    public static async Task<Tab> OpenAsync(Organisation organisation, int number)
    {
        using var answer = await organisation.Admin.SendAsync(HttpMethod.Get, organisation.Members, number & 1);
        var init = (await Person.ReadAsync(answer)).QuerySelector("[data-init*='@get(']")!.GetAttribute("data-init")!;
        var tab = new Tab(organisation, number, Regex.Unescape(Address().Match(init).Groups[1].Value));
        _ = Task.Run(tab.FollowAsync);
        return tab;
    }

    private async Task FollowAsync()
    {
        string? lastId = null;
        while (true)
        {
            if (connection.IsCancellationRequested) connection = new();
            try
            {
                using var answer = await organisation.Admin.SendAsync(HttpMethod.Get, stream, number & 1, lastId: lastId, stream: true);
                if (answer.StatusCode != HttpStatusCode.OK) Console.WriteLine($"A stream answered {(int)answer.StatusCode}.");
                if (answer.StatusCode == HttpStatusCode.NoContent) return;
                if (answer.StatusCode == HttpStatusCode.OK)
                {
                    Connections++;
                    var events = SseParser.Create(await answer.Content.ReadAsStreamAsync());
                    try
                    {
                        await foreach (var patch in events.EnumerateAsync(connection.Token))
                        {
                            // A refusal or a note about the session means that the test itself went wrong.
                            if (patch.Data.Contains("\"live-", StringComparison.Ordinal)) Console.WriteLine($"A page stopped: {patch.Data}");
                            if (!patch.Data.Contains("\"member-", StringComparison.Ordinal)) continue;
                            Patches++;
                            seen = organisation.Seen(patch.Data, seen);
                        }
                    }
                    finally { if (events.LastEventId is { Length: > 0 } id) lastId = id; }
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException) { }
            // The same pause as in LiveStream.KeepOpen.
            await Task.Delay(500 + Random.Shared.Next(1000));
        }
    }

    [GeneratedRegex("@get\\([\"']([^\"']+)[\"']")]
    private static partial Regex Address();
}

/// <summary>The processor time that each host and PostgreSQL used, as a share of one core.</summary>
internal sealed class Usage
{
    private readonly Func<Dictionary<string, double>> read;
    private readonly Dictionary<string, double> before;
    private readonly long began = Stopwatch.GetTimestamp();

    public Usage(string work, string[] hosts)
    {
        read = () =>
        {
            var used = new Dictionary<string, double>();
            var names = hosts.ToDictionary(host => File.ReadAllText(Path.Combine(work, host + ".pid")).Trim());
            foreach (var process in Process.GetProcesses())
                using (process)
                    try
                    {
                        var name = names.TryGetValue(process.Id.ToString(CultureInfo.InvariantCulture), out var host) ? host
                            : process.Id == Environment.ProcessId ? "this test" : process.ProcessName.StartsWith("postgres", StringComparison.Ordinal) ? "postgres"
                            : File.ReadAllText($"/proc/{process.Id}/cmdline").Contains("yarp.dll") ? "proxy" : null;
                        if (name is not null) used[name] = used.GetValueOrDefault(name) + process.TotalProcessorTime.TotalSeconds;
                    }
                    catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { }
            return used;
        };
        before = read();
    }

    public void Report()
    {
        var length = Stopwatch.GetElapsedTime(began).TotalSeconds;
        Console.WriteLine("  Share of one core: " + string.Join(", ", read().OrderByDescending(pair => pair.Value - before.GetValueOrDefault(pair.Key)).Select(pair => $"{pair.Key} {(pair.Value - before.GetValueOrDefault(pair.Key)) / length:P0}")));
    }
}
