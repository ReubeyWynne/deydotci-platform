using System.Collections.Concurrent;
using Npgsql;

namespace Deydotci.Platform.Signals;

/// <summary>
/// Receives the changes of every copy of the API through one connection, and gives them to the subscribers of this copy.
/// Each time it connects, it reports that everything may have changed, because it missed what happened before.
/// </summary>
public sealed class ChangeFeed(SignalConnections connections, ILogger<ChangeFeed> log) : BackgroundService
{
    private static readonly ChangeSet Everything = new(true, []);

    private readonly ConcurrentDictionary<Subscription, bool> subscriptions = new();

    /// <summary>A subscription starts with everything, so that its reader reads once after it began to listen.</summary>
    public Subscription Subscribe()
    {
        var subscription = new Subscription(this);
        subscriptions[subscription] = true;
        subscription.Pending.Add(Everything);
        return subscription;
    }

    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        while (true)
        {
            try
            {
                await using var connection = await connections.Source.OpenConnectionAsync(stopping);
                connection.Notification += (_, received) => Publish(new(false, ChangeMessage.Read(received.Payload)));
                await using (var listen = new NpgsqlCommand($"listen {ChangeSender.Channel}", connection)) await listen.ExecuteNonQueryAsync(stopping);
                Publish(Everything);
                while (true) await connection.WaitAsync(stopping);
            }
            catch (Exception ex) when (ex is NpgsqlException or IOException)
            {
                log.LogWarning(ex, "This host stopped receiving change signals. It connects again.");
            }
            await Task.Delay(Random.Shared.Next(200, 1000), stopping);
        }
    }

    private void Publish(ChangeSet changes)
    {
        foreach (var subscription in subscriptions.Keys) subscription.Pending.Add(changes);
    }

    public sealed class Subscription(ChangeFeed feed) : IDisposable
    {
        public PendingChanges Pending { get; } = new();

        public void Dispose() => feed.subscriptions.TryRemove(this, out _);
    }
}
