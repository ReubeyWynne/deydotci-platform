using Npgsql;

namespace Deydotci.Platform.Signals;

/// <summary>
/// Tells every copy of the API what a commit changed. It sends after the commit and on its own connection, because
/// PostgreSQL lets only one transaction with a notification commit at a time. A signal can therefore get lost when a host
/// stops at the wrong moment. Every live page reads again within minutes, so it then catches up.
/// </summary>
public sealed class ChangeSender(SignalConnections connections, ILogger<ChangeSender> log) : BackgroundService
{
    public const string Channel = "deydotci_changes";

    /// <summary>The first change goes at once. Later ones wait this long and then travel together.</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50), RetryDelay = TimeSpan.FromSeconds(1), LastSend = TimeSpan.FromSeconds(2);

    private readonly PendingChanges pending = new();

    public void Changed(string tenant, IEnumerable<Type> types) => pending.Add(new(false, [.. ChangeAreas.Of(tenant, types)]));

    public void Changed(string tenant, IEnumerable<Touched> touched) => pending.Add(new(false, [.. ChangeAreas.Of(tenant, touched)]));

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        while (true)
        {
            var changes = await pending.TakeAsync(stopping);
            await Task.Delay(await TrySendAsync(changes, stopping) ? Interval : RetryDelay, stopping);
        }
    }

    /// <summary>Sends what the last requests of this host changed.</summary>
    public override async Task StopAsync(CancellationToken cancellation)
    {
        await base.StopAsync(cancellation);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(LastSend);
        await TrySendAsync(pending.Take(), limit.Token);
    }

    private async Task<bool> TrySendAsync(ChangeSet changes, CancellationToken cancellation)
    {
        if (changes.Changes.Count == 0) return true;
        try
        {
            await using var connection = await connections.Source.OpenConnectionAsync(cancellation);
            await using var send = new NpgsqlCommand("select pg_notify($1, message) from unnest($2) as message", connection)
            {
                Parameters = { new() { Value = Channel }, new() { Value = ChangeMessage.Notifications(changes.Changes).ToArray() } },
            };
            await send.ExecuteNonQueryAsync(cancellation);
            return true;
        }
        catch (Exception ex) when (ex is NpgsqlException or OperationCanceledException)
        {
            pending.Add(changes);
            if (!cancellation.IsCancellationRequested) log.LogWarning(ex, "The change signals weren't sent. This host tries again.");
            return false;
        }
    }
}

/// <summary>
/// The two connections that signals need: one that listens, and one that sends. They go to the control plane's database,
/// which every copy of the API shares, wherever an organisation's own data is.
/// </summary>
/// <remarks>A connection pooler that hands out a connection for each transaction can't carry the listening one.</remarks>
public sealed class SignalConnections(string controlPlane) : IAsyncDisposable
{
    public const string ApplicationName = "deydotci signals";

    public NpgsqlDataSource Source { get; } = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(controlPlane)
    {
        // The keep-alive finds a listening connection that broke without a word.
        ApplicationName = ApplicationName, MaxPoolSize = 2, KeepAlive = 15,
    });

    public ValueTask DisposeAsync() => Source.DisposeAsync();
}
